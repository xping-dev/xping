// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Runs;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Core.Tests.Runs;

/// <summary>The cases in <c>samples/runs/</c> (Spec 023 §8) and their compact expected form.</summary>
internal static class RunCases
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Folder { get; } = RepositoryPaths.Combine("samples", "runs");

    public static IEnumerable<string> Names() =>
        Directory.GetDirectories(Folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal);

    /// <summary>The case's inputs, each session read from its file in the case folder.</summary>
    public static IReadOnlyList<RunInput> Inputs(string name)
    {
        string folder = Path.Combine(Folder, name);
        JsonArray listed = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "inputs.json")))!.AsArray();
        return
        [
            .. listed.Select(entry =>
            {
                string session = entry!["session"]!.GetValue<string>();
                SessionReadResult read = SessionDocument.Read(File.ReadAllText(Path.Combine(folder, session)));
                Assert.True(read.IsLossless, $"{name}/{session} doesn't read losslessly.");
                return new RunInput(read.Session, entry["file"]?.GetValue<string>());
            }),
        ];
    }

    public static JsonNode Expected(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, name, "expected.json")))!;

    /// <summary>The assembly in the compact form of <c>expected.json</c>.</summary>
    public static JsonNode Compact(RunAssembly assembly) => new JsonObject
    {
        ["environments"] = new JsonArray([.. assembly.Run.Environments.Select(e => (JsonNode)new JsonObject
        {
            ["key"] = e.Key,
            ["partial"] = e.Partial,
            ["sessions"] = new JsonArray([.. e.Sessions.Select(s => (JsonNode)JsonValue.Create(Id(s.SessionId)))]),
            ["tests"] = new JsonArray([.. e.Tests.Select(t => (JsonNode)new JsonObject
            {
                ["key"] = t.Key,
                ["target"] = t.Target,
                ["assembly"] = t.Assembly,
                ["attempts"] = new JsonArray([.. t.Attempts.Select(a => (JsonNode)new JsonObject
                {
                    ["sessionId"] = Id(a.Session.SessionId),
                    ["origin"] = Camel(a.Execution.Attempt.Origin.ToString()),
                    ["number"] = a.Execution.Attempt.Number,
                    ["assembledNumber"] = a.Number,
                    ["outcome"] = Camel(a.Execution.Outcome.ToString()),
                    ["indistinct"] = a.Indistinct,
                })]),
            })]),
        })]),
        ["diagnostics"] = new JsonArray([.. assembly.Diagnostics.Select(d => (JsonNode)new JsonObject
        {
            ["code"] = d.Code,
            ["severity"] = Camel(d.Severity.ToString()),
        })]),
    };

    public static string Text(JsonNode node) => node.ToJsonString(Indented);

    private static string Id(Guid id) => id.ToString("D");

    // As the session schema spells enum values.
    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
