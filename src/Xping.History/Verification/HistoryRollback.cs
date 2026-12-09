// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Fold.Internals;
using Xping.History.Verification.Internals;

namespace Xping.History.Verification;

/// <summary>
/// Plans the rollback that repairs a failed history (Spec 084 §4.5, §6 step 5): the rollback tree
/// of the last good commit, seen from a new commit on the verified one. The verifier accepts a
/// commit with that tree, so the repair is one fast-forward push.
/// </summary>
public static class HistoryRollback
{
    /// <summary>Plans the rollback to <see cref="HistoryVerification.LastGood"/>.</summary>
    /// <param name="log">The history ref's commits, as verified.</param>
    /// <param name="verification">A failed verification of <paramref name="log"/>.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The plan; or none, with the reason, when no rollback is possible.</returns>
    /// <exception cref="ArgumentException">The verification passed, or stopped on a newer major.</exception>
    public static async Task<HistoryRollbackResult> PlanAsync(
        IHistoryLog log, HistoryVerification verification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(verification);
        if (verification.Passed || verification.NewerMajor)
            throw new ArgumentException("Only a failed verification is rolled back.", nameof(verification));

        if (verification.LastGood is not { } target)
            return new HistoryRollbackResult(null, "its first commit is already bad, so no commit is good");

        IReadOnlyList<HistoryCommit> chain = await log.ChainAsync(verification.Verified, cancellationToken).ConfigureAwait(false);
        int at = chain.Select(c => c.Sha).ToList().IndexOf(target);
        if (at < 0)
            throw new ArgumentException($"The last good commit {target} is not on the chain of {verification.Verified}.", nameof(verification));

        var blobs = new ParsedBlobs(log, cancellationToken);
        IReadOnlyDictionary<string, string> good = await HistoryTreeAsync(log, target, cancellationToken).ConfigureAwait(false);
        string shortSha = HistoryMismatch.ShortSha(target);
        if (!good.TryGetValue(HistoryPaths.Meta, out string? metaBlob))
            return new HistoryRollbackResult(null, $"the last good commit {shortSha} has no meta.json");

        try
        {
            if (!(await blobs.MetaAsync(metaBlob).ConfigureAwait(false)).IsValid)
                return new HistoryRollbackResult(null, $"the last good commit {shortSha} has an invalid meta.json");

            // The first add after the target of every run and change file not at it, up to the verified commit.
            IReadOnlyDictionary<string, string> tip = good;
            var firstAdds = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = at + 1; i < chain.Count; i++)
            {
                IReadOnlyDictionary<string, string> tree = await HistoryTreeAsync(log, chain[i].Sha, cancellationToken).ConfigureAwait(false);
                foreach (KeyValuePair<string, string> file in tree)
                {
                    if (IsRunOrChange(file.Key) && !tip.ContainsKey(file.Key) && !good.ContainsKey(file.Key))
                        firstAdds.TryAdd(file.Key, file.Value);
                }

                tip = tree;
            }

            var expected = new Dictionary<string, string>(StringComparer.Ordinal);
            List<(string Path, string Blob)> files = [];
            foreach (KeyValuePair<string, string> file in good)
            {
                if (IsRunOrChange(file.Key))
                    files.Add((file.Key, file.Value));
                else
                    expected[file.Key] = file.Value;
            }

            files.AddRange(firstAdds.Select(f => (f.Key, f.Value)));
            IReadOnlySet<string> valid = await blobs.ValidAsync(files).ConfigureAwait(false);
            foreach ((string path, string blob) in files.Where(f => valid.Contains(f.Path)))
                expected[path] = blob;

            Dictionary<string, string?> paths = TreeDiff.Differing(expected, tip)
                .ToDictionary(p => p, p => expected.GetValueOrDefault(p), StringComparer.Ordinal);
            int keptRuns = firstAdds.Keys.Count(p => valid.Contains(p) && HistoryFiles.IsRun(p));
            int keptChanges = firstAdds.Keys.Count(p => valid.Contains(p) && p.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal));
            int removed = paths.Count(p => p.Value is null && IsRunOrChange(p.Key));
            return new HistoryRollbackResult(
                new HistoryRollbackPlan(target, paths, chain.Count - 1 - at, keptRuns, keptChanges, removed), null);
        }
        catch (NewerMajorException)
        {
            // The verification would have stopped on it first; a log that changed under it is no rollback.
            return new HistoryRollbackResult(null, "a file the rollback keeps was written by a newer Xping");
        }
    }

    private static async Task<IReadOnlyDictionary<string, string>> HistoryTreeAsync(
        IHistoryLog log, string commit, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string> tree = await log.TreeAsync(commit, cancellationToken).ConfigureAwait(false);
        return tree.Where(f => HistoryPaths.IsHistoryPath(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
    }

    private static bool IsRunOrChange(string path) =>
        path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal) || path.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal);
}

/// <summary>What <see cref="HistoryRollback.PlanAsync"/> found.</summary>
/// <param name="Plan">The rollback; null when none is possible.</param>
/// <param name="Refusal">Why there is no rollback, for a person; null with a plan.</param>
public sealed record HistoryRollbackResult(HistoryRollbackPlan? Plan, string? Refusal);

/// <summary>A rollback to write on the verified commit (Spec 084 §4.5, §7.3).</summary>
/// <param name="Target">The good commit it restores.</param>
/// <param name="Paths">History paths to change on the verified commit: the blob ID to write, null to delete.</param>
/// <param name="Undone">The commits after <paramref name="Target"/> that it undoes.</param>
/// <param name="KeptRuns">Run files added since <paramref name="Target"/> that it keeps.</param>
/// <param name="KeptChanges">Change files added since <paramref name="Target"/> that it keeps.</param>
/// <param name="Removed">Invalid run and change files on the verified commit that it deletes.</param>
public sealed record HistoryRollbackPlan(
    string Target, IReadOnlyDictionary<string, string?> Paths, int Undone, int KeptRuns, int KeptChanges, int Removed);
