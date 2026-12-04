// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Xping.Cli.Analysis;
using Xping.Core.Changes;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Analyze;

/// <summary>
/// The precision regression fixtures (Spec 027 §12): each <c>samples/batch/&lt;case&gt;</c> becomes a repo
/// with a base and a head commit, and its result must match <c>expected.json</c>. A failing case
/// writes its actual result under <c>artifacts/batch/</c> to review.
/// </summary>
public sealed class BatchFixtureTests
{
    // The commits' SHAs depend on the git object format, not on the case: placeholders keep the golden readable.
    private const string MergeBasePlaceholder = "<merge-base>";
    private const string HeadPlaceholder = "<head>";

    private static string[] Cases() =>
        [.. Directory.GetDirectories(RepositoryPaths.Combine("samples", "batch")).Select(folder => Path.GetFileName(folder)!).Order(StringComparer.Ordinal)];

    [Fact]
    public void EveryCaseMatchesItsGolden()
    {
        // One repo per case, one manifest over all of them: the way the study runs.
        using TempDirectory study = new();
        List<TempGitRepo> repos = [];
        Dictionary<string, (string Base, string Head)> shas = new(StringComparer.Ordinal);
        try
        {
            StringBuilder manifest = new();
            foreach (string name in Cases())
            {
                string folder = RepositoryPaths.Combine("samples", "batch", name);
                TempGitRepo repo = TempGitRepo.Init();
                repos.Add(repo);
                string baseSha = CommitTree(repo, Path.Combine(folder, "base"), "base");
                repo.Run("checkout", "-q", "-b", "head");
                shas[name] = (baseSha, CommitTree(repo, Path.Combine(folder, "head"), "head"));
                manifest.Append("{\"id\":\"").Append(name).Append("\",\"repo\":").Append(JsonSerializer.Serialize(repo.Root))
                    .Append(",\"base\":\"main\",\"head\":\"head\"}\n");
            }

            string output = Path.Combine(study.Path, "out");
            var (exitCode, _, error) = Analyzer.Run(["--manifest", study.Write("manifest.jsonl", manifest.ToString()), "--output", output]);
            Assert.True(exitCode == 0, error);

            List<string> failed = [];
            foreach ((string name, (string baseSha, string headSha)) in shas)
            {
                string json = File.ReadAllText(Path.Combine(output, name + ".json"));
                CheckResult result = Analyzer.Read(json);
                Assert.Equal(baseSha, result.Inputs.Base?.Sha);
                Assert.Equal(headSha, result.Inputs.Head?.Sha);

                string actual = Analyzer.Comparable(json)
                    .Replace(baseSha, MergeBasePlaceholder, StringComparison.Ordinal)
                    .Replace(headSha, HeadPlaceholder, StringComparison.Ordinal);
                string expected = File.ReadAllText(RepositoryPaths.Combine("samples", "batch", name, "expected.json")).ReplaceLineEndings("\n");
                if (!string.Equals(expected, actual, StringComparison.Ordinal))
                {
                    string artifact = RepositoryPaths.Combine("artifacts", "batch", name, "actual.json");
                    Directory.CreateDirectory(Path.GetDirectoryName(artifact)!);
                    File.WriteAllText(artifact, actual);
                    failed.Add(name);
                }
            }

            Assert.True(failed.Count == 0, $"Results differ from the golden, actual under artifacts/batch/: {string.Join(", ", failed)}");
        }
        finally
        {
            foreach (TempGitRepo repo in repos)
                repo.Dispose();
        }
    }

    [Fact]
    public void ThePipelinePairsTheRenamedTestsByBody()
    {
        string folder = RepositoryPaths.Combine("samples", "batch", "renamed-reformatted");
        using TempGitRepo repo = TempGitRepo.Init();
        CommitTree(repo, Path.Combine(folder, "base"), "base");
        repo.Run("checkout", "-q", "-b", "head");
        CommitTree(repo, Path.Combine(folder, "head"), "head");
        ChangeRequest change = new(
            repo.Root, ChangeMode.Commits, "main", null, null, "head", null, null,
            DiffExpected: true, ProviderMergeCommitPossible: false, AllowFetch: false);
        DiffPipeline pipeline = new(new GitChangeSource(new GitRunner()), CheckAnalyzers.Analyzers, CheckAnalyzers.Readers, TimeProvider.System);

        DiffAnalysis diff = pipeline.Analyze(new DiffRequest(repo.Root, change, null, null), TestContext.Current.CancellationToken)!;

        // Spec 017 §11.2: two renames, scores 1 and 6/7.
        Assert.All(diff.TestChanges, c => Assert.Equal((TestChangeKind.Renamed, TestPairing.Body), (c.Kind, c.PairedBy)));
        Assert.Equal([6.0 / 7, 1.0], diff.TestChanges.Select(c => c.Score!.Value).Order(), new ToleranceComparer());
        Assert.Equal(["git", "analysis"], diff.Stages.Select(s => s.Name));
    }

    private sealed class ToleranceComparer : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-9;

        public int GetHashCode(double obj) => 0;
    }

    /// <summary>Replaces the repo's files with the tree's, LF line ends, and commits.</summary>
    internal static string CommitTree(TempGitRepo repo, string tree, string message)
    {
        repo.Run("rm", "-q", "-r", "--ignore-unmatch", ".");
        foreach (string file in Directory.EnumerateFiles(tree, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(tree, file).Replace('\\', '/');
            repo.WriteBytes(relative, Encoding.UTF8.GetBytes(File.ReadAllText(file).ReplaceLineEndings("\n")));
        }

        return repo.Commit(message);
    }
}
