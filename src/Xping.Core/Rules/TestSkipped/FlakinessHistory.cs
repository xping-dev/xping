// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics.Baselines;

namespace Xping.Core.Rules.TestSkipped;

/// <summary>What history says about a flakiness claim (Spec 030 §7.3).</summary>
internal enum FlakinessVerdictKind
{
    /// <summary>Every group is clean: history doesn't back the claim.</summary>
    NotFlaky,

    /// <summary>The cited group failed first time and passed on retry: history backs the claim.</summary>
    Flaky,

    /// <summary>The cited group failed, but never passed on retry: a breakage.</summary>
    FailedNotFlaky,
}

/// <summary>One history version in one environment key and target (§7.1).</summary>
/// <param name="Version">The history version the baselines were read for.</param>
/// <param name="Stats">The group's combined statistics.</param>
internal sealed record HistoryGroup(TestVersion Version, BaselineStats Stats)
{
    /// <summary>Whether the <c>failureHistory</c> builder cites it (Spec 025 §7).</summary>
    public bool HasConfidence => Stats.Lifetime.Confidence is not null;

    /// <summary>First-attempt failures, <c>flaky</c> plus <c>fail</c> (Q16).</summary>
    public long Failures => Stats.Lifetime.FirstAttemptFailures;
}

/// <summary>What XP003 cites from history for one finding (§7.4).</summary>
/// <param name="Cited">The cited group.</param>
/// <param name="Clean">Whether every group had 0 first-attempt failures (§7.2).</param>
/// <param name="Verdict">The verdict; null without a cited claim.</param>
internal sealed record CitedHistory(HistoryGroup Cited, bool Clean, FlakinessVerdictKind? Verdict)
{
    /// <summary>The cited <c>failureHistory</c>'s confidence.</summary>
    public HistoryConfidence Confidence => Cited.Stats.Lifetime.Confidence!;
}

/// <summary>Spec 030 §7: the cited history group and the verdict of one signal.</summary>
internal static class FlakinessHistory
{
    /// <summary>The cited history of a signal; null when no group is cited (§7.2).</summary>
    /// <param name="baselines">The baseline source.</param>
    /// <param name="signal">The signal.</param>
    /// <param name="claimed">Whether the finding has a cited claim.</param>
    /// <returns>The cited history, or null.</returns>
    public static CitedHistory? For(IBaselineSource baselines, StopSignal signal, bool claimed)
    {
        List<HistoryGroup> groups = Groups(baselines, signal.HistoryVersions);
        if (groups.TrueForAll(g => g.Failures == 0))
        {
            HistoryGroup? mostRuns = First(groups.Where(g => g.HasConfidence), (a, b) => a.Stats.Lifetime.Runs > b.Stats.Lifetime.Runs);
            return mostRuns is null ? null : new CitedHistory(mostRuns, Clean: true, claimed ? FlakinessVerdictKind.NotFlaky : null);
        }

        // A clean group never hides a failing one; failures below the floor are too few to cite and
        // too many to ignore, so nothing is cited.
        HistoryGroup? failing = First(groups.Where(g => g.HasConfidence && g.Failures > 0), Worse);
        if (failing is null)
            return null;

        FlakinessVerdictKind? verdict = !claimed ? null
            : failing.Stats.Lifetime.FlakyRuns > 0 ? FlakinessVerdictKind.Flaky
            : FlakinessVerdictKind.FailedNotFlaky;
        return new CitedHistory(failing, Clean: false, verdict);
    }

    // §7.1: per history version, its baselines grouped per environment and target, each combined.
    private static List<HistoryGroup> Groups(IBaselineSource baselines, IReadOnlyList<TestVersion> versions)
    {
        List<HistoryGroup> groups = [];
        foreach (TestVersion version in versions)
        {
            // History is untrusted: a source may repeat a baseline, which Combine refuses.
            TestBaseline[] found =
            [
                .. baselines.ForDeclaration(DeclarationKeys.Of(version.Test))
                    .Where(b => b is not null)
                    .DistinctBy(b => (b.TestKey, b.EnvironmentKey, b.Target)),
            ];
            foreach (BaselineGroup group in BaselineStatistics.Group(found))
                groups.Add(new HistoryGroup(version, BaselineStatistics.Combine(group.Cases)));
        }

        return groups;
    }

    // The most first-attempt failures, then the highest first-attempt rate.
    private static bool Worse(HistoryGroup a, HistoryGroup b)
    {
        if (a.Failures != b.Failures)
            return a.Failures > b.Failures;
        return (a.Stats.Lifetime.FirstAttemptFailureRate?.Rate ?? 0) > (b.Stats.Lifetime.FirstAttemptFailureRate?.Rate ?? 0);
    }

    // Ties go to the first in §7.1's order: only a strictly better group replaces the best so far.
    private static HistoryGroup? First(IEnumerable<HistoryGroup> groups, Func<HistoryGroup, HistoryGroup, bool> better)
    {
        HistoryGroup? best = null;
        foreach (HistoryGroup group in groups)
        {
            if (best is null || better(group, best))
                best = group;
        }

        return best;
    }
}
