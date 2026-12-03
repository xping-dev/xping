// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Spikes.RoslynPerf;

/// <summary>One changed <c>.cs</c> file of a replayed commit. A null blob is a side that doesn't exist (added or deleted).</summary>
internal sealed record ChangedFile(string Path, string? BaseBlob, string? HeadBlob, bool IsTest);

/// <summary>A replayed commit: the real PRs of Spec 009 §4.</summary>
internal sealed record ReplayCommit(string Sha, List<ChangedFile> Files);

/// <summary>Picks the real PRs of Spec 009 §4 from first-parent history, using trees only (no blobs needed).</summary>
internal static class Replay
{
    private const string NoBlob = "0000000000000000000000000000000000000000";

    /// <summary>
    /// The last <paramref name="count"/> first-parent commits that change at least one test <c>.cs</c>
    /// file. A commit at the shallow boundary has no parent to diff against and is skipped.
    /// </summary>
    public static List<ReplayCommit> Commits(string repo, int count)
    {
        string log = Git.Run(repo, "log", "--first-parent", "--diff-merges=first-parent", "--raw", "--no-renames",
            "--no-abbrev", "--format=@%H %P", "-n", "3000", "HEAD");

        List<ReplayCommit> commits = [];
        ReplayCommit? current = null;
        foreach (string line in log.Split('\n'))
        {
            if (line.StartsWith('@'))
            {
                Add(commits, current);
                if (commits.Count == count)
                    return commits;
                string[] parts = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                current = parts.Length > 1 ? new ReplayCommit(parts[0], []) : null;
                continue;
            }

            // :100644 100644 <old> <new> M\t<path>
            if (current is null || !line.StartsWith(':'))
                continue;
            int tab = line.IndexOf('\t', StringComparison.Ordinal);
            string path = line[(tab + 1)..];
            if (!TestPaths.IsCSharp(path))
                continue;
            string[] meta = line[1..tab].Split(' ');
            current.Files.Add(new ChangedFile(path, meta[2] == NoBlob ? null : meta[2], meta[3] == NoBlob ? null : meta[3], TestPaths.IsTest(path)));
        }

        Add(commits, current);
        return commits;
    }

    /// <summary>Every blob the replay reads, for one batched prefetch.</summary>
    public static IEnumerable<string> Blobs(List<ReplayCommit> commits) =>
        commits.SelectMany(c => c.Files).SelectMany(f => new[] { f.BaseBlob, f.HeadBlob }).OfType<string>().Distinct(StringComparer.Ordinal);

    private static void Add(List<ReplayCommit> commits, ReplayCommit? commit)
    {
        if (commit is not null && commit.Files.Any(f => f.IsTest))
            commits.Add(commit);
    }
}
