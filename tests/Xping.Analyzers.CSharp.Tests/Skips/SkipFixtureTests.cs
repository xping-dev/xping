// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Analyzers.CSharp.Skips;
using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests.Skips;

/// <summary>
/// The <c>samples/skips/</c> cases (Spec 015 §13): each folder's <c>old.cs</c> and <c>new.cs</c>,
/// with every live test's skip and every disabled test, against <c>expected.json</c>.
/// </summary>
/// <remarks>TODO(spec): Spec 015 phase 3 adds the helper cases to <c>reach</c>.</remarks>
public sealed class SkipFixtureTests
{
    // The folders of §13's table.
    public static TheoryData<string> Cases { get; } =
    [
        "xunit",
        "nunit",
        "mstest",
        "case-skips",
        "reach",
        "precedence",
        "not-skips",
        "commented-out",
        "preprocessor",
        "attribute-removed",
    ];

    private static readonly string Root = RepositoryPaths.Combine("samples", "skips");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Theory]
    [MemberData(nameof(Cases))]
    public void EverySkipFixtureMatchesItsExpectedFile(string name)
    {
        string folder = Path.Combine(Root, name);
        JsonObject actual = Extract(folder);
        string expectedPath = Path.Combine(folder, "expected.json");
        JsonNode? expected = File.Exists(expectedPath) ? JsonNode.Parse(File.ReadAllText(expectedPath)) : null;

        if (!JsonNode.DeepEquals(expected, actual))
        {
            // artifacts/ is ignored by git: review the file, then copy it over expected.json.
            string written = RepositoryPaths.Combine("artifacts", "skips", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, actual.ToJsonString(Indented) + "\n");
            Assert.Fail($"{name}: the extraction differs from expected.json. Actual output written to {written}.");
        }
    }

    [Fact]
    public void EverySkipFolderTheSpecListsExists()
    {
        string[] folders = [.. Directory.GetDirectories(Root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The table in Spec 015 §13 names every folder in backticks in its first column.
        string spec = File.ReadAllText(RepositoryPaths.Combine("docs", "specs", "core", "015-csharp-skip-extraction.md"));
        string table = spec[spec.IndexOf("## 13.", StringComparison.Ordinal)..spec.IndexOf("## 14.", StringComparison.Ordinal)];
        HashSet<string> listed = [.. table.Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|')[1].Trim().Trim('`'))];

        Assert.Equal([.. Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)], folders);
        Assert.All(folders, f => Assert.Contains(f, listed));
    }

    [Fact]
    public void EverySkipRowIsUsedByAFixture()
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (string folder in Directory.GetDirectories(Root))
        {
            foreach (string source in Directory.GetFiles(folder, "*.cs"))
            {
                foreach ((_, ExtractedSkip extracted) in SkipHarness.Extract(File.ReadAllText(source)))
                    used.UnionWith(extracted.UsedRows);
            }
        }

        string[] unused = [.. SkipPatterns.Default.Rows.Select(r => r.Id).Where(id => !used.Contains(id))];
        Assert.True(unused.Length == 0, $"Rows no fixture uses: {string.Join(", ", unused)}");
    }

    [Fact]
    public void TheProblem2SkipKeepsItsFlakyReason()
    {
        string source = File.ReadAllText(RepositoryPaths.Combine("samples", "facts", "problem2-hollowed", "new.cs"));
        SkipFact skip = SkipHarness.Extract(source)
            .Single(t => t.Name.EndsWith(".Calculate_CrossBorderOrder_AddsSurcharge", StringComparison.Ordinal))
            .Extracted.Skip!;

        Assert.Equal(SkipHow.Attribute, skip.How);
        Assert.Equal("flaky", skip.Reason);
        Assert.False(skip.Conditional);
        Assert.False(skip.Cases);
    }

    // Run by hand after a change to the extractor or a fixture's sources; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateSkipFixtures()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            string folder = Path.Combine(Root, name);
            File.WriteAllText(Path.Combine(folder, "expected.json"), Extract(folder).ToJsonString(Indented) + "\n");
        }
    }

    // The pair as one modified file, so the new side's attributeRemoved reads the old (§10.4).
    private static JsonObject Extract(string folder)
    {
        FileFacts facts = new CSharpTestAnalyzer().Analyze(
            new SourceFilePair(
                "Tests.cs",
                null,
                FileChangeStatus.Modified,
                "csharp",
                File.ReadAllText(Path.Combine(folder, "old.cs")),
                File.ReadAllText(Path.Combine(folder, "new.cs"))),
            TestContext.Current.CancellationToken);

        JsonNode file = JsonNode.Parse(FactsJson.Write(new ChangeSetFacts { Files = [facts] }))!["files"]![0]!;
        return new JsonObject
        {
            ["old"] = Side(file["old"]!),
            ["new"] = Side(file["new"]!),
        };
    }

    // §13: each live test's name and skip, every disabled test in full, in canonical order.
    private static JsonArray Side(JsonNode side)
    {
        JsonArray tests = [];
        foreach (JsonNode test in side["tests"]?.AsArray().OfType<JsonNode>() ?? [])
        {
            if (test["disabled"] is not null)
            {
                tests.Add(test.DeepClone());
                continue;
            }

            JsonObject entry = new() { ["name"] = test["name"]!.DeepClone() };
            if (test["skip"] is { } skip)
                entry["skip"] = skip.DeepClone();
            tests.Add(entry);
        }

        return tests;
    }
}
