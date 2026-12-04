// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Analyzers.CSharp.Timeouts;
using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests.Timeouts;

/// <summary>
/// The <c>samples/timeouts/</c> cases (Spec 014 §12.1): each folder's <c>old.cs</c> and
/// <c>new.cs</c>, with every test's timeouts, against <c>expected.json</c>.
/// </summary>
public sealed class TimeoutFixtureTests
{
    // The folders of §12.1's table.
    public static TheoryData<string> Cases { get; } =
    [
        "slow-runner",
        "framework-attributes",
        "cancellation",
        "waits",
        "delay-race",
        "elapsed",
        "completion",
        "polling",
        "values",
        "helpers",
        "not-limits",
        "preprocessor",
    ];

    private static readonly string Root = RepositoryPaths.Combine("samples", "timeouts");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryTimeoutFixtureMatchesItsExpectedFile(string name)
    {
        string folder = Path.Combine(Root, name);
        JsonObject actual = Extract(folder);
        string expectedPath = Path.Combine(folder, "expected.json");
        JsonNode? expected = File.Exists(expectedPath) ? JsonNode.Parse(File.ReadAllText(expectedPath)) : null;

        if (!JsonNode.DeepEquals(expected, actual))
        {
            // artifacts/ is ignored by git: review the file, then copy it over expected.json.
            string written = RepositoryPaths.Combine("artifacts", "timeouts", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, actual.ToJsonString(Indented) + "\n");
            Assert.Fail($"{name}: the extraction differs from expected.json. Actual output written to {written}.");
        }
    }

    [Fact]
    public void EveryTimeoutFolderTheSpecListsExists()
    {
        string[] folders = [.. Directory.GetDirectories(Root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The table in Spec 014 §12.1 names every folder in backticks in its first column.
        string spec = File.ReadAllText(RepositoryPaths.Combine("docs", "specs", "core", "014-csharp-timeout-extraction.md"));
        string table = spec[spec.IndexOf("### 12.1", StringComparison.Ordinal)..spec.IndexOf("### 12.2", StringComparison.Ordinal)];
        HashSet<string> listed = [.. table.Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|')[1].Trim().Trim('`'))];

        Assert.Equal([.. Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)], folders);
        Assert.All(folders, f => Assert.Contains(f, listed));
    }

    [Fact]
    public void EveryPatternRowIsUsedByAFixture()
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (string folder in Directory.GetDirectories(Root))
        {
            foreach (string source in Directory.GetFiles(folder, "*.cs"))
            {
                foreach ((_, ExtractedTimeouts extracted) in TimeoutHarness.Extract(File.ReadAllText(source)))
                    used.UnionWith(extracted.UsedRows);
            }
        }

        string[] unused = [.. TimeoutPatterns.Default.Rows.Select(r => r.Id).Where(id => !used.Contains(id))];
        Assert.True(unused.Length == 0, $"Rows no fixture uses: {string.Join(", ", unused)}");
    }

    [Fact]
    public void TheSlowRunnerTimeoutIsRaisedEightTimes()
    {
        string folder = Path.Combine(Root, "slow-runner");
        TimeoutFact old = Assert.Single(Problem1(Path.Combine(folder, "old.cs")));
        TimeoutFact @new = Assert.Single(Problem1(Path.Combine(folder, "new.cs")));

        Assert.Equal("cancellationToken", old.Source);
        Assert.Equal(new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = 250 }, old.Value);
        Assert.Equal(new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = 2000 }, @new.Value);
        Assert.Equal(8, @new.Value.Ms / old.Value.Ms);

        static IReadOnlyList<TimeoutFact> Problem1(string path) =>
            TimeoutHarness.Extract(File.ReadAllText(path)).Single(t => t.Name.EndsWith(".ProcessesBatchUnder250ms", StringComparison.Ordinal)).Extracted.Timeouts;
    }

    // Run by hand after a change to the extractor or a fixture's sources; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateTimeoutFixtures()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            string folder = Path.Combine(Root, name);
            File.WriteAllText(Path.Combine(folder, "expected.json"), Extract(folder).ToJsonString(Indented) + "\n");
        }
    }

    private static JsonObject Extract(string folder) => new()
    {
        ["old"] = TimeoutHarness.Json(TimeoutHarness.Extract(File.ReadAllText(Path.Combine(folder, "old.cs")))),
        ["new"] = TimeoutHarness.Json(TimeoutHarness.Extract(File.ReadAllText(Path.Combine(folder, "new.cs")))),
    };
}
