// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests.Assertions;

/// <summary>
/// The <c>samples/assertions/</c> cases (Spec 013 §14.1): each folder's <c>old.cs</c> and
/// <c>new.cs</c>, with every test's assertions and helper calls, against <c>expected.json</c>.
/// </summary>
public sealed class AssertionFixtureTests
{
    // Every folder of §14.1's table.
    public static TheoryData<string> Cases { get; } =
    [
        "xunit",
        "nunit-classic",
        "nunit-constraints",
        "mstest",
        "fluentassertions",
        "shouldly",
        "moq",
        "nsubstitute",
        "fakeiteasy",
        "conditions",
        "levels",
        "trivial",
        "subjects",
        "throws",
        "helpers",
        "site",
        "containers",
        "imports",
        "unrowed",
        "preprocessor",
    ];

    private static readonly string Root = RepositoryPaths.Combine("samples", "assertions");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryAssertionFixtureMatchesItsExpectedFile(string name)
    {
        string folder = Path.Combine(Root, name);
        JsonObject actual = Extract(folder);
        string expectedPath = Path.Combine(folder, "expected.json");
        JsonNode? expected = File.Exists(expectedPath) ? JsonNode.Parse(File.ReadAllText(expectedPath)) : null;

        if (!JsonNode.DeepEquals(expected, actual))
        {
            // artifacts/ is ignored by git: review the file, then copy it over expected.json.
            string written = RepositoryPaths.Combine("artifacts", "assertions", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, actual.ToJsonString(Indented) + "\n");
            Assert.Fail($"{name}: the extraction differs from expected.json. Actual output written to {written}.");
        }
    }

    [Fact]
    public void EveryAssertionFolderTheSpecListsExists()
    {
        string[] folders = [.. Directory.GetDirectories(Root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The table in Spec 013 §14.1 names every folder in backticks in its first column.
        string spec = File.ReadAllText(RepositoryPaths.Combine("docs", "specs", "core", "013-csharp-assertion-extraction.md"));
        string table = spec[spec.IndexOf("### 14.1", StringComparison.Ordinal)..spec.IndexOf("### 14.2", StringComparison.Ordinal)];
        HashSet<string> listed = [.. table.Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .SelectMany(l => l.Split('|')[1].Split(','))
            .Select(c => c.Trim().Trim('`'))];

        Assert.Equal([.. Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)], folders);
        Assert.All(folders, f => Assert.Contains(f, listed));
    }

    [Fact]
    public void EveryTableRowIsUsedByAFixture()
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (string folder in Directory.GetDirectories(Root))
        {
            foreach (string source in Directory.GetFiles(folder, "*.cs"))
            {
                foreach ((_, ExtractedAssertions extracted) in AssertionHarness.Extract(File.ReadAllText(source)))
                    used.UnionWith(extracted.UsedMatchers);
            }
        }

        // Each phase adds its tables and their folders together, so every table present is covered.
        // A constraint row counts as used when any of its forms is (§6.3).
        foreach (AssertionTable table in AssertionTables.All)
        {
            string[] unused = [.. table.AllRows.Select(r => r.MatcherId).Where(id => !used.Contains(id))];
            Assert.True(unused.Length == 0, $"{table.Library}: rows no fixture uses: {string.Join(", ", unused)}");
        }
    }

    // Run by hand after a change to the extractor or a fixture's sources; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateAssertionFixtures()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            string folder = Path.Combine(Root, name);
            File.WriteAllText(Path.Combine(folder, "expected.json"), Extract(folder).ToJsonString(Indented) + "\n");
        }
    }

    private static JsonObject Extract(string folder) => new()
    {
        ["old"] = AssertionHarness.Json(AssertionHarness.Extract(File.ReadAllText(Path.Combine(folder, "old.cs")))),
        ["new"] = AssertionHarness.Json(AssertionHarness.Extract(File.ReadAllText(Path.Combine(folder, "new.cs")))),
    };
}
