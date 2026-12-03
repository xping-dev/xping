// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>
/// The <c>samples/discovery/</c> cases (Spec 012 §11.2): each folder's files discovered one at a
/// time, and its entries from one identity scan over all of them.
/// </summary>
public sealed class DiscoveryFixtureTests
{
    // §11.2's table, in its order.
    public static TheoryData<string> Cases { get; } =
    [
        "xunit-attributes",
        "nunit-attributes",
        "mstest-attributes",
        "theory-framework",
        "mstest-test-class",
        "fingerprint-literals",
        "comment-markers",
        "marker-conflicts",
        "inheritance-cross-file",
        "inheritance-ambiguous",
        "same-name-two-projects",
        "nested-generic-partial",
        "preprocessor",
        "parse-error",
    ];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Theory]
    [MemberData(nameof(Cases))]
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
    public void EveryDiscoveryFolderTheSpecListsExists()
    {
        string root = RepositoryPaths.Combine("samples", "discovery");
        string[] folders = [.. Directory.GetDirectories(root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The table in Spec 012 §11.2 names every folder in backticks in its first column.
        string spec = File.ReadAllText(RepositoryPaths.Combine("docs", "specs", "core", "012-csharp-test-discovery.md"));
        string table = spec[spec.IndexOf("### 11.2", StringComparison.Ordinal)..spec.IndexOf("### 11.3", StringComparison.Ordinal)];
        string[] listed = [.. table.Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .SelectMany(l => l.Split('|')[1].Split(','))
            .Select(c => c.Trim().Trim('`'))
            .Order(StringComparer.Ordinal)];

        Assert.Equal(listed, folders);
        Assert.Equal([.. Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)], folders);
    }

    private static JsonObject Discover(string folder)
    {
        JsonArray files = [];
        JsonArray diagnostics = [];
        List<SourceFile> sources = [.. Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Select(f => new SourceFile(Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText(f)))
            .OrderBy(f => f.Path, StringComparer.Ordinal)];

        foreach (SourceFile source in sources)
        {
            string path = source.Path;
            FileDiscovery discovery = CSharpTestDiscovery.Discover(path, source.Text, TestContext.Current.CancellationToken);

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
            }

            files.Add(new JsonObject { ["path"] = path, ["parsed"] = discovery.Parsed, ["tests"] = tests });
            foreach (Core.Diagnostics.Diagnostic d in discovery.Diagnostics)
                diagnostics.Add(new JsonObject { ["code"] = d.Code, ["file"] = d.File, ["line"] = d.Line });
        }

        IdentityScan scan = new CSharpIdentityScanner().Scan(sources, TestContext.Current.CancellationToken);
        if (TestFiles.IncompleteDiagnostic(new Dictionary<TestFileSkip, IReadOnlyList<string>>(), scan.Unparsed) is { } incomplete)
            diagnostics.Add(new JsonObject { ["code"] = incomplete.Code, ["message"] = incomplete.Message });

        return new JsonObject
        {
            ["entries"] = new JsonArray([.. scan.Entries.Select(e => new JsonObject
            {
                ["runName"] = e.RunName,
                ["fingerprint"] = e.Entry.Fingerprint,
                ["declaringName"] = e.Entry.DeclaringFullyQualifiedName,
                ["parameterized"] = e.Entry.IsParameterized,
            })]),
            ["files"] = files,
            ["diagnostics"] = diagnostics,
        };
    }
}
