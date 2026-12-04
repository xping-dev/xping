// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics;
using Xping.Core.Statistics.Baselines;
using Xping.Session.Identity;

namespace Xping.Core.Rules.TimeoutLoosened;

/// <summary>What history says about the old limit (Spec 029 §7.3), in the table's order.</summary>
internal enum TimeoutVerdictKind
{
    /// <summary>A whole-test limit was already below p99.</summary>
    LimitTight,

    /// <summary>A slow runner explains a timeout and production code didn't change.</summary>
    Rerun,

    /// <summary>A slow runner explains a timeout, but production code changed too.</summary>
    SuiteSlowdown,

    /// <summary>Every candidate's p99 fits under the old limit.</summary>
    LimitHeld,
}

/// <summary>One environment key and target with a duration baseline for the test (§7.1).</summary>
/// <param name="Stats">The group's combined statistics.</param>
/// <param name="Durations">Its durations; never null for a candidate.</param>
/// <param name="Factor">The runner slowdown of the session that ran the test (§7.2); null when none.</param>
internal sealed record TimeoutCandidate(BaselineStats Stats, DurationStats Durations, SlowdownFactor? Factor)
{
    /// <summary>The candidate's p99, <c>P</c> in §7.3.</summary>
    public double P99 => Durations.P99Ms;
}

/// <summary>What XP002 cites from history for one finding (§7.4).</summary>
/// <param name="Cited">The cited candidate.</param>
/// <param name="Verdict">The verdict; null when none.</param>
/// <param name="OldMs">The old limit <c>L</c> the verdict was built from; null without a verdict signal.</param>
/// <param name="ProductionChanged">Whether the diff changed production code.</param>
/// <param name="Confidence">The weakest confidence of what is cited.</param>
internal sealed record TimeoutHistory(
    TimeoutCandidate Cited,
    TimeoutVerdictKind? Verdict,
    double? OldMs,
    bool ProductionChanged,
    HistoryConfidence? Confidence);

/// <summary>
/// XP002's verdict from history (Spec 029 §7). One instance per evaluation, so each environment's
/// slowdown is computed once.
/// </summary>
internal sealed class TimeoutVerdicts
{
    private const string WholeTestSource = "frameworkAttribute";

    private readonly IBaselineSource _baselines;
    private readonly TestRun? _results;
    private readonly SlowdownExclusions? _exclusions;
    private readonly bool _productionChanged;
    private readonly Dictionary<string, RunnerSlowdowns> _slowdowns = new(StringComparer.Ordinal);

    public TimeoutVerdicts(IBaselineSource baselines, TestRun? results, IReadOnlyList<ChangedFile>? changedFiles, IReadOnlyList<TestChange> changes)
    {
        _baselines = baselines;
        _results = results;
        _exclusions = SlowdownExclusions.From(changedFiles, changes);
        _productionChanged = changedFiles?.Any(f => f.Role == FileRole.Production) == true;
    }

    /// <summary>What history says about one group's signals; null without a candidate (§7.1).</summary>
    /// <param name="group">The group.</param>
    /// <param name="signals">Its signals, in priority order; not empty.</param>
    /// <returns>The cited history, or null.</returns>
    public TimeoutHistory? For(ChangeGroup group, IReadOnlyList<TimeoutSignal> signals)
    {
        // §7.3: the primary signal, or the first with a declared old limit when it has none.
        TimeoutSignal? verdictSignal = signals.FirstOrDefault(s => TimeoutPairing.Declared(s.Old.Limit) is not null);
        TestVersion historyVersion = (verdictSignal ?? signals[0]).Old.Owner;

        List<TimeoutCandidate> candidates = Candidates(group, historyVersion);
        if (candidates.Count == 0)
            return null;

        TimeoutCandidate highest = Highest(candidates, c => c.P99);
        if (verdictSignal is null || TimeoutPairing.Declared(verdictSignal.Old.Limit) is not { } limit)
            return History(highest, null, null);

        bool wholeTest = string.Equals(verdictSignal.Old.Limit.Source, WholeTestSource, StringComparison.Ordinal);
        List<TimeoutCandidate> above = [.. candidates.Where(c => c.P99 > limit)];
        if (wholeTest && above.Count > 0)
            return History(Highest(above, c => c.P99), TimeoutVerdictKind.LimitTight, limit);

        List<TimeoutCandidate> explain = [.. candidates.Where(c => Explains(c, limit))];
        if (explain.Count > 0)
        {
            TimeoutVerdictKind kind = _productionChanged ? TimeoutVerdictKind.SuiteSlowdown : TimeoutVerdictKind.Rerun;
            return History(Highest(explain, c => c.Factor!.Factor), kind, limit);
        }

        return History(highest, above.Count == 0 ? TimeoutVerdictKind.LimitHeld : null, limit);
    }

    // §7.3: the old limit cleared p99, and this runner was slow enough to push a normal run past it.
    private static bool Explains(TimeoutCandidate candidate, double limit) =>
        candidate.P99 <= limit
        && candidate.Factor is { } factor
        && factor.Factor >= TimeoutLoosenedRule.SlowRunnerFactor
        && candidate.P99 * factor.Factor > limit;

    private TimeoutHistory History(TimeoutCandidate cited, TimeoutVerdictKind? verdict, double? limit) =>
        new(
            cited,
            verdict,
            limit,
            _productionChanged,
            HistoryConfidences.Weakest(
            [
                cited.Durations.Confidence(DurationQuantile.P99),
                cited.Factor is { } factor ? HistoryConfidences.ForRuns(factor.Tests) : null,
            ]));

    // §7.1: baselines under the old test's keys, grouped per environment and target; those the run
    // has when it has any; then the floor.
    private List<TimeoutCandidate> Candidates(ChangeGroup group, TestVersion historyVersion)
    {
        HashSet<string> newKeys = new(group.New.SelectMany(v => DeclarationKeys.Of(v.Test)), StringComparer.Ordinal);

        // History is untrusted: a source may repeat a baseline, which Combine refuses.
        TestBaseline[] found =
        [
            .. _baselines.ForDeclaration(DeclarationKeys.Of(historyVersion.Test))
                .Where(b => b is not null)
                .DistinctBy(b => (b.TestKey, b.EnvironmentKey, b.Target)),
        ];

        List<(BaselineGroup Group, EnvironmentRun? Environment, AssembledTest? Test)> groups =
        [
            .. BaselineStatistics.Group(found).Select(g =>
            {
                EnvironmentRun? environment = _results?.Environments
                    .FirstOrDefault(e => string.Equals(e.Key, g.EnvironmentKey, StringComparison.Ordinal));
                AssembledTest? test = environment?.Tests.FirstOrDefault(t =>
                    string.Equals(t.Target, g.Target, StringComparison.Ordinal)
                    && newKeys.Contains(IdentityKeys.DeclarationKey(t.Key)));
                return (g, test is null ? null : environment, test);
            }),
        ];

        if (groups.Exists(g => g.Test is not null))
            groups.RemoveAll(g => g.Test is null);

        List<TimeoutCandidate> candidates = [];
        foreach ((BaselineGroup g, EnvironmentRun? environment, AssembledTest? test) in groups)
        {
            BaselineStats stats = BaselineStatistics.Combine(g.Cases);
            if (stats.Durations is { } durations)
                candidates.Add(new TimeoutCandidate(stats, durations, Factor(environment, test)));
        }

        return candidates;
    }

    // §7.2: the factor of the session of the last attempt of the first matching test.
    private SlowdownFactor? Factor(EnvironmentRun? environment, AssembledTest? test)
    {
        if (environment is null || test is null || test.Attempts.Count == 0)
            return null;

        if (!_slowdowns.TryGetValue(environment.Key, out RunnerSlowdowns? slowdowns))
            _slowdowns[environment.Key] = slowdowns = RunnerSlowdown.Compute(environment, _baselines, _exclusions);

        return slowdowns.For(test.Attempts[^1].Session);
    }

    // Ties go to the first in Group order (§7.3).
    private static TimeoutCandidate Highest(List<TimeoutCandidate> candidates, Func<TimeoutCandidate, double> value)
    {
        TimeoutCandidate best = candidates[0];
        for (int i = 1; i < candidates.Count; i++)
        {
            if (value(candidates[i]) > value(best))
                best = candidates[i];
        }

        return best;
    }
}
