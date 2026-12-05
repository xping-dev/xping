// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Json.Schema;
using Xping.Reporters.Tests.Json;
using Xping.Testing;

namespace Xping.Reporters.Tests.Sarif;

/// <summary>The SARIF twins of the check result goldens (Spec 037 §11, §14).</summary>
public sealed class SarifGoldenTests
{
    // Parsed once: the validator registers a schema by its $id and refuses to register it twice.
    private static readonly Lazy<JsonSchema> Schema = new(() =>
        JsonSchema.FromText(File.ReadAllText(RepositoryPaths.Combine("samples", "sarif", "sarif-schema-2.1.0.json"))));

    /// <summary>Every golden but <c>batch</c>: <c>analyze</c> writes no SARIF (§12).</summary>
    public static IEnumerable<string> Names =>
        CheckResultSamples.All.Keys.Where(name => name != "batch").Order(StringComparer.Ordinal);

    public static TheoryData<string> Goldens() => [.. Names];

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EachGoldenHasItsSarifTwin(string name) =>
        Assert.Equal(File.ReadAllBytes(PathOf(name)), SarifFixtures.Bytes(CheckResultSamples.All[name]));

    [Fact]
    public void EveryTwinHasAGolden() =>
        Assert.Equal(
            Names,
            Directory.GetFiles(CheckResultSamples.Directory, "*.sarif")
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EveryLogMatchesTheSarifSchema(string name)
    {
        EvaluationResults results = Validate(File.ReadAllText(PathOf(name), Encoding.UTF8));

        Assert.True(results.IsValid, Describe(results));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EveryLogMeetsGitHubsRequirements(string name)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(PathOf(name), Encoding.UTF8));
        JsonElement run = document.RootElement.GetProperty("runs")[0];

        foreach (JsonElement rule in run.GetProperty("tool").GetProperty("driver").GetProperty("rules").EnumerateArray())
        {
            Assert.NotEmpty(rule.GetProperty("shortDescription").GetProperty("text").GetString()!);
            Assert.NotEmpty(rule.GetProperty("fullDescription").GetProperty("text").GetString()!);
            Assert.NotEmpty(rule.GetProperty("help").GetProperty("text").GetString()!);
        }

        if (!run.TryGetProperty("results", out JsonElement results))
            return;

        foreach (JsonElement result in results.EnumerateArray())
        {
            Assert.NotEmpty(result.GetProperty("ruleId").GetString()!);
            Assert.NotEmpty(result.GetProperty("message").GetProperty("text").GetString()!);
            JsonElement physical = result.GetProperty("locations")[0].GetProperty("physicalLocation");
            Assert.NotEmpty(physical.GetProperty("artifactLocation").GetProperty("uri").GetString()!);
            Assert.True(physical.GetProperty("region").GetProperty("startLine").GetInt32() >= 1);
            Assert.NotEmpty(result.GetProperty("partialFingerprints").EnumerateObject());
        }
    }

    [Fact]
    public void TheEmptyLogHasAnEmptyResultsArray()
    {
        string log = SarifFixtures.Empty();

        Assert.True(Validate(log).IsValid, Describe(Validate(log)));
        using JsonDocument document = JsonDocument.Parse(log);
        JsonElement run = document.RootElement.GetProperty("runs")[0];
        Assert.Equal(0, run.GetProperty("results").GetArrayLength());
        JsonElement invocation = Assert.Single(run.GetProperty("invocations").EnumerateArray());
        Assert.True(invocation.GetProperty("executionSuccessful").GetBoolean());
        Assert.False(invocation.TryGetProperty("toolExecutionNotifications", out _));

        using JsonDocument full = JsonDocument.Parse(File.ReadAllText(PathOf("full"), Encoding.UTF8));
        Assert.Equal(
            full.RootElement.GetProperty("runs")[0].GetProperty("tool").GetRawText(),
            run.GetProperty("tool").GetRawText());
    }

    [Fact]
    public void AWrittenLogMatchesTheSarifSchema()
    {
        // The unit tests' edge cases together: related spans, a base location, suppressions of both
        // kinds, an unknown rule and notifications.
        string log = SarifFixtures.Text(SarifFixtures.Mixed());

        Assert.True(Validate(log).IsValid, Describe(Validate(log)));
    }

    // Run by hand after a change to the writer or a golden; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateSarifGoldens()
    {
        foreach (string name in Names)
            File.WriteAllBytes(PathOf(name), SarifFixtures.Bytes(CheckResultSamples.All[name]));
    }

    private static string PathOf(string name) => Path.Combine(CheckResultSamples.Directory, name + ".sarif");

    private static EvaluationResults Validate(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return Schema.Value.Evaluate(
            document.RootElement,
            new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });
    }

    private static string Describe(EvaluationResults results) =>
        string.Join(
            Environment.NewLine,
            (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));
}
