// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Rules.Fingerprints;

namespace Xping.Cli.Analysis;

/// <summary>Builds the fingerprint search for a diff (Spec 033 §4.4, §4.5).</summary>
internal static class FingerprintSearches
{
    /// <summary>
    /// The search of the diff's head (the head commit, or the working tree in <c>WorkingTree</c>
    /// mode) with the diff's classification, prefetched with every value the rules may ask for.
    /// A prefetch failure is kept by the search, so only XP006 and XP007 fail (XPD030).
    /// </summary>
    /// <param name="diff">The diff.</param>
    /// <param name="git">Runs git.</param>
    /// <param name="repoRoot">The repository's top-level folder.</param>
    /// <param name="readers">The marker readers.</param>
    /// <param name="time">Measures the prefetch.</param>
    /// <param name="noLazyFetch">
    /// True when git may not fetch a missing blob: <c>check</c> without a context (Spec 038 §3).
    /// A missing blob then fails the search, so only XP006 and XP007 fail (XPD030).
    /// </param>
    /// <param name="cancellationToken">Kills git and propagates.</param>
    /// <returns>The search, and the prefetch time for the <c>analysis</c> stage.</returns>
    public static PreparedSearch Create(
        DiffAnalysis diff,
        GitRunner git,
        string repoRoot,
        IReadOnlyList<IFingerprintMarkerReader> readers,
        TimeProvider time,
        bool noLazyFetch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentNullException.ThrowIfNull(time);

        long started = time.GetTimestamp();
        GitFingerprintSearch search = diff.Changes.Range.Mode == ChangeMode.WorkingTree
            ? GitFingerprintSearch.ForWorkingTree(git, repoRoot, diff.Classification, readers)
            : GitFingerprintSearch.ForCommit(git, repoRoot, diff.Changes.Range.HeadSha, diff.Classification, readers, noLazyFetch);
        search.Prefetch(FingerprintValues.Of(diff.TestChanges), cancellationToken);
        return new PreparedSearch(search, (long)time.GetElapsedTime(started).TotalMilliseconds);
    }

    /// <summary>The diff with <paramref name="prepared"/>'s time added to its <c>analysis</c> stage (Spec 027 §5.4).</summary>
    /// <param name="diff">The diff.</param>
    /// <param name="prepared">The search.</param>
    /// <returns>The diff with its stages updated.</returns>
    public static DiffAnalysis WithPrefetchTime(DiffAnalysis diff, PreparedSearch prepared)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentNullException.ThrowIfNull(prepared);
        return diff with
        {
            Stages = [.. diff.Stages.Select(stage => stage.Name == "analysis" ? stage with { DurationMs = stage.DurationMs + prepared.PrefetchMs } : stage)],
        };
    }
}

/// <summary>What <see cref="FingerprintSearches.Create"/> returns.</summary>
/// <param name="Search">The prefetched search.</param>
/// <param name="PrefetchMs">How long the prefetch took.</param>
internal sealed record PreparedSearch(GitFingerprintSearch Search, long PrefetchMs);
