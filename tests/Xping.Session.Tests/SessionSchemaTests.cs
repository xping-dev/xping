// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Xping.Session.Models;
using Xping.Session.Serialization;
using Xping.Session.Store;
using Xping.Testing;

namespace Xping.Session.Tests;

public sealed class SessionSchemaTests
{
    // Spec 001 §3.9: exactly these leave the machine never.
    private static readonly string[] Sensitive =
    [
        "environment.runner.name",
        "executions[].failure.message",
        "executions[].failure.stackTrace",
    ];

    // Every other leaf. A new schema property must be added here or to Sensitive.
    private static readonly string[] NotSensitive =
    [
        "schemaVersion", "producer.name", "producer.version", "sessionId", "startedAt", "endedAt", "state",
        "run.provider", "run.repository", "run.runId", "run.runAttempt", "run.commitSha", "run.branch",
        "run.pullRequest.number", "run.pullRequest.baseBranch", "run.pullRequest.headBranch",
        "environment.key", "environment.keySource",
        "environment.runnerClass.os", "environment.runnerClass.arch", "environment.runnerClass.image",
        "environment.runnerClass.pool", "environment.runnerClass.tags",
        "environment.job.name", "environment.job.matrixLeg",
        "environment.runner.type", "environment.runner.cpuCount",
        "executions[].identity.key", "executions[].identity.keyKind", "executions[].identity.fingerprint",
        "executions[].identity.fullyQualifiedName", "executions[].identity.concreteClass",
        "executions[].identity.caseId", "executions[].identity.caseIdSource", "executions[].identity.displayName",
        "executions[].identity.assembly", "executions[].identity.source.file", "executions[].identity.source.line",
        "executions[].identity.indistinct",
        "executions[].target", "executions[].attempt.number", "executions[].attempt.origin",
        "executions[].attempt.retryAttribute", "executions[].outcome", "executions[].durationMs",
        "executions[].startedAt", "executions[].timeoutBudget.kind", "executions[].timeoutBudget.ms",
        "executions[].failure.exceptionType", "executions[].failure.site",
        "executions[].failure.signature.version", "executions[].failure.signature.hash",
        "executions[].failure.signature.dialect", "executions[].failure.signature.quality",
        "executions[].failure.signature.exceptionType", "executions[].failure.signature.site",
    ];

    // Parsed once: the validator registers a schema by its $id and refuses to register it twice.
    private static readonly Lazy<JsonSchema> Schema = new(() =>
        JsonSchema.FromText(File.ReadAllText(RepositoryPaths.Combine("schema", "session.schema.json"))));

    private static readonly string[] NotSchemaValidByDesign = ["future-minor.json", "future-major.json"];

    public static TheoryData<string> SampleSessions()
    {
        var data = new TheoryData<string>();
        foreach (string file in Directory.GetFiles(SessionSamples.Directory, "*.json").Order(StringComparer.Ordinal))
        {
            if (!NotSchemaValidByDesign.Contains(Path.GetFileName(file)))
                data.Add(Path.GetFileName(file));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SampleSessions))]
    public void EverySampleSessionMatchesTheSchema(string file)
    {
        EvaluationResults results = Validate(JsonNode.Parse(File.ReadAllText(Path.Combine(SessionSamples.Directory, file))));

        Assert.True(results.IsValid, Describe(results));
    }

    /// <summary>Every session the SDK wrote for this repository's fixtures (Spec 061 §10), relative to <c>samples/</c>.</summary>
    public static TheoryData<string> SdkSessions()
    {
        string samples = RepositoryPaths.Combine("samples");
        return
        [
            .. Directory.GetFiles(Path.Combine(samples, "sessions", "sdk"), "*.input.json")
                .Concat(Directory.GetFiles(Path.Combine(samples, "identity"), "sdk.json", SearchOption.AllDirectories))
                .Select(f => Path.GetRelativePath(samples, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
    }

    [Theory]
    [MemberData(nameof(SdkSessions))]
    public void EverySdkSessionMatchesTheSchema(string file)
    {
        EvaluationResults results = Validate(JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("samples", file))));

        Assert.True(results.IsValid, Describe(results));
    }

    [Theory]
    [InlineData("future-minor.json")]
    [InlineData("future-major.json")]
    public void TheFutureFixturesAreNotSchemaValid(string file) =>
        Assert.False(Validate(JsonNode.Parse(File.ReadAllText(Path.Combine(SessionSamples.Directory, file)))).IsValid);

    [Fact]
    public void WhatTheWriterWritesMatchesTheSchema()
    {
        SessionReadResult read = SessionDocument.Read(SessionSamples.Read("full.json"));

        EvaluationResults results = Validate(JsonNode.Parse(SessionDocument.Write(read.Session)));

        Assert.True(results.IsValid, Describe(results));
    }

    /// <summary>
    /// The SDK's write path (Spec 061 §8): every property of <c>full.json</c>, through the public store,
    /// gunzipped from disk.
    /// </summary>
    [Fact]
    public void AStoredSessionMatchesTheSchema()
    {
        string root = Directory.CreateTempSubdirectory("xping-stored-schema-").FullName;
        try
        {
            TestSession session = SessionDocument.Read(SessionSamples.Read("full.json")).Session;
            LocalSessionStore store = LocalSessionStore.Open(storePath: root);

            Assert.True(store.Write(session));

            string file = Assert.Single(Directory.GetFiles(store.SessionsPath!));
            using var gzip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            EvaluationResults results = Validate(JsonNode.Parse(reader.ReadToEnd()));

            Assert.True(results.IsValid, Describe(results));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SchemaVersionInCodeMatchesTheSchemaFile()
    {
        JsonNode schema = LoadSchema();

        Assert.Equal(SessionSchema.Current, schema["properties"]!["schemaVersion"]!["const"]!.GetValue<string>());
        Assert.Contains("schemaVersion", schema["required"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("urn:xping:schema:session:v1", schema["$id"]!.GetValue<string>());
    }

    [Fact]
    public void EverySchemaPropertyIsClassifiedForSensitivity()
    {
        JsonNode schema = LoadSchema();
        var leaves = new Dictionary<string, bool>(StringComparer.Ordinal);
        Walk(schema, schema, string.Empty, leaves);

        Assert.Equal(Sensitive.Order(StringComparer.Ordinal), leaves.Where(l => l.Value).Select(l => l.Key).Order(StringComparer.Ordinal));
        Assert.Equal(NotSensitive.Order(StringComparer.Ordinal), leaves.Where(l => !l.Value).Select(l => l.Key).Order(StringComparer.Ordinal));
    }

    private static JsonNode LoadSchema() =>
        JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("schema", "session.schema.json")))!;

    private static EvaluationResults Validate(JsonNode? instance)
    {
        using JsonDocument document = JsonDocument.Parse(instance!.ToJsonString());

        return Schema.Value.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });
    }

    private static string Describe(EvaluationResults results) =>
        string.Join(
            Environment.NewLine,
            (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));

    private static void Walk(JsonNode root, JsonNode node, string path, Dictionary<string, bool> leaves)
    {
        while (node["$ref"] is JsonValue reference)
            node = root["$defs"]![reference.GetValue<string>().Split('/')[^1]]!;

        if (node["properties"] is JsonObject properties)
        {
            foreach (KeyValuePair<string, JsonNode?> property in properties)
                Walk(root, property.Value!, path.Length == 0 ? property.Key : path + "." + property.Key, leaves);
        }
        else if (node["oneOf"] is JsonArray branches)
        {
            foreach (JsonNode? branch in branches)
                Walk(root, branch!, path, leaves);
        }
        else if (node["items"] is JsonNode items && Resolve(root, items)["properties"] is not null)
        {
            Walk(root, items, path + "[]", leaves);
        }
        else
        {
            bool sensitive = node["x-xping-sensitive"]?.GetValue<bool>() == true;
            leaves[path] = leaves.GetValueOrDefault(path) || sensitive;
        }
    }

    private static JsonNode Resolve(JsonNode root, JsonNode node) =>
        node["$ref"] is JsonValue reference ? root["$defs"]![reference.GetValue<string>().Split('/')[^1]]! : node;
}
