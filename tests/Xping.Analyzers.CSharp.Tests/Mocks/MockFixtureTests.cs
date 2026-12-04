// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Analyzers.CSharp.Mocks;
using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests.Mocks;

/// <summary>
/// The <c>samples/mocks/</c> cases (Spec 016 §11.1): each folder's <c>old.cs</c> and <c>new.cs</c>,
/// with every test's mocks, constructions, guess and assertion origins, against <c>expected.json</c>.
/// </summary>
public sealed class MockFixtureTests
{
    // Every folder of §11.1's table.
    public static TheoryData<string> Cases { get; } =
    [
        "moq",
        "nsubstitute",
        "fakeiteasy",
        "autofixture",
        "constructions",
        "members",
        "value-origin",
        "class-under-test",
        "imports",
        "negative",
    ];

    private static readonly string Root = RepositoryPaths.Combine("samples", "mocks");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryMockFixtureMatchesItsExpectedFile(string name)
    {
        string folder = Path.Combine(Root, name);
        JsonObject actual = Extract(folder);
        string expectedPath = Path.Combine(folder, "expected.json");
        JsonNode? expected = File.Exists(expectedPath) ? JsonNode.Parse(File.ReadAllText(expectedPath)) : null;

        if (!JsonNode.DeepEquals(expected, actual))
        {
            // artifacts/ is ignored by git: review the file, then copy it over expected.json.
            string written = RepositoryPaths.Combine("artifacts", "mocks", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, actual.ToJsonString(Indented) + "\n");
            Assert.Fail($"{name}: the extraction differs from expected.json. Actual output written to {written}.");
        }
    }

    [Fact]
    public void EveryMockFolderTheSpecListsExists()
    {
        string[] folders = [.. Directory.GetDirectories(Root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The table in Spec 016 §11.1 names every folder in backticks in its first column.
        string spec = File.ReadAllText(RepositoryPaths.Combine("docs", "specs", "core", "016-csharp-mock-extraction.md"));
        string table = spec[spec.IndexOf("### 11.1", StringComparison.Ordinal)..spec.IndexOf("### 11.2", StringComparison.Ordinal)];
        HashSet<string> listed = [.. table.Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|')[1].Trim().Trim('`'))];

        Assert.Equal([.. Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)], folders);
        Assert.All(folders, f => Assert.Contains(f, listed));
    }

    [Fact]
    public void EveryMockRowIsUsedByAFixture()
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (string folder in Directory.GetDirectories(Root))
        {
            foreach (string source in Directory.GetFiles(folder, "*.cs"))
            {
                foreach ((_, ExtractedMocks extracted) in MockHarness.Extract(File.ReadAllText(source)))
                    used.UnionWith(extracted.UsedRows);
            }
        }

        string[] unused = [.. MockPatterns.Default.Rows.Select(r => r.Id).Where(id => !used.Contains(id))];
        Assert.True(unused.Length == 0, $"Rows no fixture uses: {string.Join(", ", unused)}");
    }

    // Run by hand after a change to the extractor or a fixture's sources; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateMockFixtures()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            string folder = Path.Combine(Root, name);
            File.WriteAllText(Path.Combine(folder, "expected.json"), Extract(folder).ToJsonString(Indented) + "\n");
        }
    }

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

    // §11.1: each test's name, mocks, constructions and guess, and each assertion's span and
    // valueOrigin, in Spec 003's JSON form and canonical order.
    private static JsonArray Side(JsonNode side)
    {
        JsonArray tests = [];
        foreach (JsonNode test in side["tests"]?.AsArray().OfType<JsonNode>() ?? [])
        {
            JsonObject entry = new() { ["name"] = test["name"]!.DeepClone() };
            if (test["assertions"] is JsonArray assertions)
            {
                JsonArray origins = [];
                foreach (JsonNode assertion in assertions.OfType<JsonNode>())
                {
                    JsonObject item = new() { ["span"] = assertion["span"]!.DeepClone() };
                    if (assertion["valueOrigin"] is { } origin)
                        item["valueOrigin"] = origin.DeepClone();
                    origins.Add(item);
                }

                entry["assertions"] = origins;
            }

            foreach (string field in new[] { "mocks", "constructions", "classUnderTest" })
            {
                if (test[field] is { } value)
                    entry[field] = value.DeepClone();
            }

            tests.Add(entry);
        }

        return tests;
    }
}
