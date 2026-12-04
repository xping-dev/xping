// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using Xping.Core.Facts;
using Xping.Core.Matching;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>
/// The <c>samples/matching/</c> cases (Spec 017 §11.2): each folder's <c>old/</c> and <c>new/</c>
/// trees through <see cref="CSharpTestAnalyzer"/> and the matcher, against <c>expected.txt</c>.
/// </summary>
public sealed class MatchingFixtureTests
{
    // The folders of §11.2's table.
    public static TheoryData<string> Cases { get; } =
    [
        "rename-in-place",
        "move-to-file",
        "move-with-fingerprint",
        "reformatted",
        "split",
        "merge",
        "delete-and-add-same-body",
        "near-copies",
        "copy-paste-new-test",
        "deleted-near-copy",
        "commented-out",
        "name-kept-new-fingerprint",
        "skip-added",
    ];

    private static readonly string Root = RepositoryPaths.Combine("samples", "matching");

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryMatchingFixtureGivesItsExpectedChanges(string name)
    {
        string folder = Path.Combine(Root, name);
        TestMatch match = Run(folder);
        string actual = Changes(match);
        string expectedPath = Path.Combine(folder, "expected.txt");
        string? expected = File.Exists(expectedPath) ? File.ReadAllText(expectedPath).ReplaceLineEndings("\n") : null;

        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            // artifacts/ is ignored by git: review the file, then copy it over expected.txt. The
            // candidates beside it show the scores behind each change.
            string written = RepositoryPaths.Combine("artifacts", "matching", name + ".txt");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, actual);
            File.WriteAllText(Path.ChangeExtension(written, ".candidates.txt"), Candidates(match));
            Assert.Fail($"{name}: the changes differ from expected.txt. Actual output written to {written}.\n{actual}");
        }
    }

    [Fact]
    public void EveryFixtureTheSpecListsExists()
    {
        string[] folders = [.. Directory.GetDirectories(Root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The table in Spec 017 §11.2 names every folder in backticks in its first column.
        string spec = File.ReadAllText(RepositoryPaths.Combine("docs", "specs", "core", "017-test-change-matcher.md"));
        string table = spec[spec.IndexOf("### 11.2", StringComparison.Ordinal)..spec.IndexOf("## 12.", StringComparison.Ordinal)];
        string[] listed = [.. table.Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|')[1].Trim().Trim('`'))
            .Order(StringComparer.Ordinal)];

        Assert.Equal(listed, folders);
        string[] cases = [.. Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)];
        Assert.Equal(listed, cases);
        Assert.All(folders, f => Assert.True(File.Exists(Path.Combine(Root, f, "expected.txt")), $"{f} has no expected.txt."));
    }

    // Run by hand after a change to the analyzer, the matcher or a fixture; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateMatchingFixtures()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            string folder = Path.Combine(Root, name);
            File.WriteAllText(Path.Combine(folder, "expected.txt"), Changes(Run(folder)));
        }
    }

    // Each path under old/ or new/ is one file of the change set; a file equal on both sides is
    // unchanged and so not in it (§3).
    private static TestMatch Run(string folder)
    {
        string oldRoot = Path.Combine(folder, "old");
        string newRoot = Path.Combine(folder, "new");
        string[] paths = [.. Relative(oldRoot).Union(Relative(newRoot), StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        CSharpTestAnalyzer analyzer = new();
        List<FileFacts> files = [];
        foreach (string path in paths)
        {
            string? oldText = Read(oldRoot, path);
            string? newText = Read(newRoot, path);
            if (string.Equals(oldText, newText, StringComparison.Ordinal))
                continue;

            FileChangeStatus status = oldText is null ? FileChangeStatus.Added
                : newText is null ? FileChangeStatus.Deleted
                : FileChangeStatus.Modified;
            FileFacts facts = analyzer.Analyze(
                new SourceFilePair(path, null, status, "csharp", oldText, newText),
                TestContext.Current.CancellationToken);

            // A fixture whose source doesn't parse would show nothing about matching.
            Assert.True(
                facts.Old is null or { Analysis: SideAnalysis.Analyzed } && facts.New is null or { Analysis: SideAnalysis.Analyzed },
                $"{folder}: {path} was not analyzed.");
            files.Add(facts);
        }

        TestMatch match = TestChangeMatcher.Match(new ChangeSetFacts { Files = files }, TestContext.Current.CancellationToken);
        Assert.Empty(match.Diagnostics);
        return match;
    }

    private static string Changes(TestMatch match)
    {
        StringBuilder text = new();
        foreach (TestChange change in match.Changes)
            text.Append(Line(change)).Append('\n');
        return text.ToString();
    }

    private static string Candidates(TestMatch match)
    {
        StringBuilder text = new();
        foreach (PairingCandidate candidate in match.Candidates)
        {
            text.Append(Lower(candidate.Outcome.ToString()))
                .Append(' ').Append(Version(candidate.Old))
                .Append(" -> ").Append(Version(candidate.New))
                .Append(' ').Append(Lower(candidate.Measure.ToString()))
                .Append(' ').Append(candidate.Score.ToString("0.000", CultureInfo.InvariantCulture))
                .Append(" runnerUp ").Append(candidate.RunnerUp.ToString("0.000", CultureInfo.InvariantCulture))
                .Append('\n');
        }

        return text.ToString();
    }

    // §11.2: <kind> <old path>:<old name> -> <new path>:<new name> <pairedBy> <score>, then
    // `old-disabled` or `new-disabled` when that side is a disabled test, and `ambiguousWith` with the other side's tests.
    private static string Line(TestChange change)
    {
        StringBuilder line = new();
        line.Append(Lower(change.Kind.ToString()))
            .Append(' ').Append(Version(change.Old))
            .Append(" -> ").Append(Version(change.New))
            .Append(' ').Append(change.PairedBy is { } how ? Lower(how.ToString()) : "-")
            .Append(' ').Append(change.Score is { } score ? score.ToString("0.000", CultureInfo.InvariantCulture) : "-");

        if (change.Old?.Test.Disabled is not null)
            line.Append(" old-disabled");
        if (change.New?.Test.Disabled is not null)
            line.Append(" new-disabled");
        if (change.AmbiguousWith.Count > 0)
            line.Append(" ambiguousWith ").Append(string.Join(',', change.AmbiguousWith.Select(Version)));

        return line.ToString();
    }

    private static string Version(TestVersion? version) =>
        version is null ? "-" : version.Path + ":" + version.Test.Name;

    // The enums' JSON form.
    private static string Lower(string value) => JsonNamingPolicy.CamelCase.ConvertName(value);

    private static IEnumerable<string> Relative(string root) =>
        Directory.Exists(root)
            ? Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            : [];

    private static string? Read(string root, string path)
    {
        string full = Path.Combine(root, path);
        return File.Exists(full) ? File.ReadAllText(full) : null;
    }
}
