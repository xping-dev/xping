// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.Testing;

namespace Xping.History.Tests;

public sealed class HistorySchemaTests
{
    private static readonly Lazy<JsonSchema> Schema = new(() =>
        JsonSchema.FromText(
            File.ReadAllText(RepositoryPaths.Combine("schema", "history.schema.json")),
            new BuildOptions { SchemaRegistry = new SchemaRegistry() }));

    public static TheoryData<string> SampleFiles { get; } = [.. ValidSamples()];

    [Theory]
    [MemberData(nameof(SampleFiles))]
    public void TheSampleHistoryValidates(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        byte[] bytes = File.ReadAllBytes(Path.Combine(HistoryModels.SamplesDirectory, relativePath));
        using JsonDocument document = JsonDocument.Parse(bytes);

        EvaluationResults results = Schema.Value.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        Assert.True(results.IsValid, Describe(results));

        // The samples are canonical: reading and writing them back gives the same bytes.
        string path = relativePath.Replace('\\', '/');
        byte[] written = document.RootElement.GetProperty("kind").GetString() switch
        {
            "meta" => HistoryJson.Write(Valid(HistoryJson.ReadMeta(bytes, path))),
            "run" => HistoryJson.Write(Valid(HistoryJson.ReadRun(bytes, path))),
            "state" => HistoryJson.Write(Valid(HistoryJson.ReadState(bytes, path))),
            _ => HistoryJson.Write(Valid(HistoryJson.ReadShard(bytes, path, SampleState().Window)), SampleState().Window),
        };
        Assert.Equal(Encoding.UTF8.GetString(bytes), Encoding.UTF8.GetString(written));
    }

    [Fact]
    public void TheSampleHistoryIsConsistent()
    {
        StatsState state = SampleState();
        string[] runs = [.. ValidSamples().Where(p => p.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))];

        // Three run files, two folded, one pending; the folded runs exist.
        Assert.Equal(3, runs.Length);
        Assert.Equal(2, state.Folded.Count);
        Assert.All(state.Folded, f => Assert.Contains(f.Path, runs));

        // One empty fold marker per folded run (§6.4), and no other.
        string[] markers = [.. Directory.GetFiles(Path.Combine(HistoryModels.SamplesDirectory, "stats", "folded")).Order(StringComparer.Ordinal)];
        Assert.Equal(state.Folded.Select(f => HistoryPaths.FoldMarker(f.Path)), markers.Select(m => HistoryPaths.Folded + Path.GetFileName(m)));
        Assert.All(markers, m => Assert.Equal(0, new FileInfo(m).Length));

        // Every entry sits in the shard its declaration key hashes to.
        foreach (string shard in ValidSamples().Where(p => p.StartsWith(HistoryPaths.Shards, StringComparison.Ordinal)))
        {
            StatsShard read = Valid(HistoryJson.ReadShard(File.ReadAllBytes(Path.Combine(HistoryModels.SamplesDirectory, shard)), shard, state.Window));
            Assert.All(read.Entries, e => Assert.Equal(shard, HistoryPaths.Shard(e.Key)));
        }
    }

    [Theory]
    [InlineData("meta")]
    [InlineData("run")]
    [InlineData("state")]
    [InlineData("shard")]
    public void EveryFileKindHasSchemaVersionAndKind(string kind)
    {
        JsonNode schema = JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("schema", "history.schema.json")))!;

        string[] required = [.. schema["$defs"]![kind]!["required"]!.AsArray().Select(n => n!.GetValue<string>())];
        Assert.Equal(["schemaVersion", "kind"], required[..2]);
        Assert.Equal(kind, schema["$defs"]![kind]!["properties"]!["kind"]!["const"]!.GetValue<string>());
        Assert.Equal("urn:xping:schema:history:v1", schema["$id"]!.GetValue<string>());

        // Writers put both first, in that order.
        byte[] written = kind switch
        {
            "meta" => HistoryJson.Write(HistoryModels.Meta()),
            "run" => HistoryJson.Write(HistoryModels.Run()),
            "state" => HistoryJson.Write(HistoryModels.State()),
            _ => HistoryJson.Write(HistoryModels.Shard(), 100),
        };
        Assert.StartsWith($"{{\"schemaVersion\":\"{HistoryJson.CurrentVersion}\",\"kind\":\"{kind}\",", Encoding.UTF8.GetString(written), StringComparison.Ordinal);
    }

    [Fact]
    public void TheEmbeddedSchemaIsTheRepositorySchema()
    {
        using Stream stream = typeof(HistoryJson).Assembly.GetManifestResourceStream("Xping.History.Serialization.history.schema.json")!;
        using var reader = new StreamReader(stream);

        Assert.Equal(File.ReadAllText(RepositoryPaths.Combine("schema", "history.schema.json")), reader.ReadToEnd());
    }

    internal static T Valid<T>(HistoryRead<T> read)
        where T : class
    {
        Assert.True(read.IsValid, read.Diagnostic?.Message);
        return read.Value;
    }

    private static StatsState SampleState() =>
        Valid(HistoryJson.ReadState(File.ReadAllBytes(Path.Combine(HistoryModels.SamplesDirectory, "stats", "state.json")), HistoryPaths.State));

    private static IEnumerable<string> ValidSamples() =>
        Directory.GetFiles(HistoryModels.SamplesDirectory, "*.json", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(HistoryModels.SamplesDirectory, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith("invalid/", StringComparison.Ordinal) && !f.StartsWith(HistoryPaths.Folded, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    private static string Describe(EvaluationResults results) =>
        string.Join(
            Environment.NewLine,
            (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));
}
