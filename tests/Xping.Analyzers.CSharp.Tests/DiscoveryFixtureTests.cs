// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>The <c>samples/discovery/</c> cases (Spec 012 §11.2), one file at a time.</summary>
public sealed class DiscoveryFixtureTests
{
    // TODO(spec): Spec 012 phase 3 — the cross-file folders (inheritance-cross-file,
    // inheritance-ambiguous, same-name-two-projects, nested-generic-partial) go through the scan.
    public static TheoryData<string> PerFileCases { get; } =
    [
        "xunit-attributes",
        "nunit-attributes",
        "mstest-attributes",
        "theory-framework",
        "mstest-test-class",
        "fingerprint-literals",
        "comment-markers",
        "marker-conflicts",
        "preprocessor",
        "parse-error",
    ];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Theory]
    [MemberData(nameof(PerFileCases))]
    public void EveryDiscoveryFixtureMatchesItsExpectedFile(string name)
    {
        string folder = RepositoryPaths.Combine("samples", "discovery", name);
        JsonNode actual = Discover(folder);
        string expectedPath = Path.Combine(folder, "expected.json");
        JsonNode? expected = File.Exists(expectedPath) ? JsonNode.Parse(File.ReadAllText(expectedPath)) : null;

        if (!JsonNode.DeepEquals(expected, actual))
        {
            // artifacts/ is ignored by git: review the file, then copy it over expected.json.
            string written = RepositoryPaths.Combine("artifacts", "discovery", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, actual.ToJsonString(Indented) + "\n");
            Assert.Fail($"{name}: the discovery differs from expected.json. Actual output written to {written}.");
        }
    }

    [Fact]
    public void EveryPerFileFolderIsListed()
    {
        string root = RepositoryPaths.Combine("samples", "discovery");
        string[] folders = [.. Directory.GetDirectories(root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        Assert.Equal([.. PerFileCases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)], folders);
    }

    private static JsonObject Discover(string folder)
    {
        JsonArray files = [];
        List<JsonObject> entries = [];
        JsonArray diagnostics = [];

        foreach (string file in Directory.GetFiles(folder, "*.cs").Order(StringComparer.Ordinal))
        {
            string path = Path.GetFileName(file);
            FileDiscovery discovery = CSharpTestDiscovery.Discover(path, File.ReadAllText(file), TestContext.Current.CancellationToken);
            ClassResolver resolver = new(discovery.Classes);

            JsonArray tests = [];
            foreach (DiscoveredTest test in discovery.Tests)
            {
                tests.Add(new JsonObject
                {
                    ["declaringName"] = test.DeclaringName,
                    ["line"] = test.Line,
                    ["framework"] = test.Framework,
                    ["parameterized"] = test.Parameterized,
                    ["fingerprint"] = test.Fingerprint,
                    ["markers"] = new JsonArray([.. test.Markers.Select(m => JsonValue.Create(m))]),
                });

                foreach (string runOn in resolver.RunsOn(test))
                {
                    entries.Add(new JsonObject
                    {
                        ["runName"] = runOn + "." + test.MethodName,
                        ["fingerprint"] = test.Fingerprint,
                        ["declaringName"] = test.DeclaringName,
                        ["parameterized"] = test.Parameterized,
                    });
                }
            }

            files.Add(new JsonObject { ["path"] = path, ["parsed"] = discovery.Parsed, ["tests"] = tests });
            foreach (Core.Diagnostics.Diagnostic d in discovery.Diagnostics)
                diagnostics.Add(new JsonObject { ["code"] = d.Code, ["file"] = d.File, ["line"] = d.Line });
        }

        // Ordered and distinct as the scan's entries are (§9.3).
        List<JsonObject> ordered = [.. entries
            .DistinctBy(e => e.ToJsonString())
            .OrderBy(e => (string)e["runName"]!, StringComparer.Ordinal)
            .ThenBy(e => (string)e["declaringName"]!, StringComparer.Ordinal)
            .ThenBy(e => (string?)e["fingerprint"] ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(e => (bool)e["parameterized"]!)];

        return new JsonObject
        {
            ["entries"] = new JsonArray([.. ordered]),
            ["files"] = files,
            ["diagnostics"] = diagnostics,
        };
    }
}
