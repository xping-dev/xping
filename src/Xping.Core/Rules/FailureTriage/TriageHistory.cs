// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics.Baselines;
using Xping.Session.Identity;
using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.FailureTriage;

/// <summary>Why no baseline is cited, for the <c>noEvidence</c> message (Spec 032 §10.3).</summary>
internal enum HistoryGap
{
    /// <summary><c>Baselines</c> is null.</summary>
    NoBaselines,

    /// <summary>A shared group (§4.2): history isn't read.</summary>
    Shared,

    /// <summary>§6.1's Unclear case with a clean candidate that has a confidence.</summary>
    Disagree,

    /// <summary>Some candidate exists, none citable.</summary>
    TooLittle,

    /// <summary>No candidate at all.</summary>
    None,
}

/// <summary>What XP005 reads from history for one group (Spec 032 §6).</summary>
/// <param name="Baseline">The cited baseline; null when none is cited.</param>
/// <param name="Stats">Its statistics; null when none is cited.</param>
/// <param name="OwnEnvironment">Whether it is the failing execution's own environment and target.</param>
/// <param name="Gap">Why nothing is cited; ignored when a baseline is cited.</param>
/// <param name="Signature">The failure attempt's matches in the window; null when not comparable (§6.3).</param>
internal sealed record TriageHistory(
    TestBaseline? Baseline,
    BaselineStats? Stats,
    bool OwnEnvironment,
    HistoryGap Gap,
    SignatureMatches? Signature)
{
    /// <summary>
    /// The lowest lifetime first-attempt rate that reads as flaky (Spec 032 §6.2, Spec 005 §6.7). A
    /// code constant, revisited with the first teams' history.
    /// </summary>
    public const double FlakyRateFloor = 0.01;

    /// <summary>Whether a baseline is cited.</summary>
    public bool Cited => Stats is not null;

    /// <summary>The newest window samples are two or more final failures.</summary>
    public bool MainBroken => Stats is { Recent.Confidence: not null, TrailingFinalFailures: >= 2 };

    /// <summary>The lifetime rate is at least the floor, and the window has a <c>flaky</c> run.</summary>
    public bool FlakyOnMain =>
        Stats is { Lifetime.Confidence: not null } s
        && (s.Lifetime.FirstAttemptFailureRate?.Rate ?? 0) >= FlakyRateFloor
        && s.Recent.FlakyRuns >= 1;

    /// <summary>No first-attempt failure in the lifetime.</summary>
    public bool NeverFailsOnMain => Stats is { Lifetime.Confidence: not null, Lifetime.FirstAttemptFailures: 0 };

    /// <summary>History with a confidence that is neither flaky nor clean.</summary>
    public bool FailsOnMain => Stats is { Lifetime.Confidence: not null } && !FlakyOnMain && !NeverFailsOnMain;

    /// <summary>The failure attempt's signature is among the window's failures.</summary>
    public bool SeenOnMain => Signature is { Matches: >= 1 };

    /// <summary>The failure attempt's signature isn't among the window's signed failures.</summary>
    public bool NewOnMain => Signature is { Matches: 0 };

    /// <summary>The <c>failureHistory</c> confidence: lifetime runs.</summary>
    public HistoryConfidence? LifetimeConfidence => Stats?.Lifetime.Confidence;

    /// <summary>The <c>recentFailures</c> and <c>signatureHistory</c> confidence: the window length.</summary>
    public HistoryConfidence? WindowConfidence => Stats is null ? null : HistoryConfidences.ForRuns(Stats.Recent.Runs);

    /// <summary>Nothing cited.</summary>
    /// <param name="gap">Why.</param>
    /// <returns>The empty history.</returns>
    public static TriageHistory Without(HistoryGap gap) => new(null, null, false, gap, null);

    /// <summary>
    /// The history of a group (§6). Call only for a group that is neither indistinct nor shared,
    /// with baselines.
    /// </summary>
    /// <param name="baselines">The baseline source.</param>
    /// <param name="group">The group.</param>
    /// <returns>What is cited.</returns>
    public static TriageHistory Of(IBaselineSource baselines, FailingGroup group)
    {
        string key = group.Key;
        string environment = group.Environment.Key;
        string? target = group.Target;

        // §6.1 step 1: the own environment wins when it has a confidence.
        TestBaseline? own = baselines.Find(key, environment, target);
        if (own is not null && BaselineStatistics.Of(own) is { Lifetime.Confidence: not null } ownStats)
            return Cite(own, ownStats, ownEnvironment: true, group);

        // History is untrusted: a source may return nulls, other keys or repeats.
        Candidate[] candidates =
        [
            .. baselines.ForDeclaration([IdentityKeys.DeclarationKey(key)])
                .Where(b => b is not null
                            && string.Equals(b.TestKey, key, StringComparison.Ordinal)
                            && (target is null || string.Equals(b.Target, target, StringComparison.Ordinal)))
                .DistinctBy(b => (b.EnvironmentKey, b.Target))
                .OrderBy(b => b.EnvironmentKey, StringComparer.Ordinal)
                .ThenBy(b => b.Target is not null)
                .ThenBy(b => b.Target, StringComparer.Ordinal)
                .Select(b => new Candidate(b, BaselineStatistics.Of(b))),
        ];

        HistoryGap gap = candidates.Length > 0 || own is not null ? HistoryGap.TooLittle : HistoryGap.None;
        if (Array.TrueForAll(candidates, c => c.Failures == 0))
        {
            Candidate? mostRuns = First(candidates.Where(c => c.HasConfidence), (a, b) => a.Stats.Lifetime.Runs > b.Stats.Lifetime.Runs);
            return mostRuns is null ? Without(gap) : Cite(mostRuns.Baseline, mostRuns.Stats, ownEnvironment: false, group);
        }

        // A clean environment never hides a failing one (Spec 030 §7.2).
        Candidate? failing = First(candidates.Where(c => c.HasConfidence && c.Failures > 0), Worse);
        if (failing is not null)
            return Cite(failing.Baseline, failing.Stats, ownEnvironment: false, group);

        // Unclear: failures only below the floor.
        return Without(candidates.Any(c => c.HasConfidence) ? HistoryGap.Disagree : HistoryGap.TooLittle);
    }

    /// <summary>
    /// Whether every trailing <c>fail</c> sample has the failure attempt's signature (Spec 032 §10.3,
    /// <c>mainBroken</c>'s "the same way"). Unsigned failures never match: history needs a signature.
    /// </summary>
    /// <param name="signature">The failure attempt's signature; null when it has none.</param>
    /// <returns>Whether they all failed the same way.</returns>
    public bool TrailingFailuresMatch(FailureSignature? signature)
    {
        if (Baseline is null || signature is null)
            return false;

        BaselineSample[] window = [.. BaselineStatistics.Samples(Baseline)];
        int trailing = 0;
        for (int i = window.Length - 1; i >= 0 && window[i].Outcome == RunOutcome.Fail; i--)
        {
            if (!Same(window[i].Signature, signature))
                return false;
            trailing++;
        }

        return trailing > 0;
    }

    private static TriageHistory Cite(TestBaseline baseline, BaselineStats stats, bool ownEnvironment, FailingGroup group)
    {
        // §6.3: comparable when the window has a confidence and a signed failure.
        SignatureMatches? matches = null;
        if (group.First.FailureAttempt.Execution.Failure?.Signature is { } signature && stats.Recent.Confidence is not null)
        {
            SignatureMatches m = BaselineStatistics.MatchSignature(baseline, signature);
            if (m.FailuresWithSignature >= 1)
                matches = m;
        }

        return new TriageHistory(baseline, stats, ownEnvironment, HistoryGap.None, matches);
    }

    private static bool Same(FailureSignature? a, FailureSignature b) =>
        a is not null
        && a.Version == b.Version
        && a.Dialect == b.Dialect
        && string.Equals(a.Hash, b.Hash, StringComparison.Ordinal);

    // The most first-attempt failures, then the highest first-attempt rate.
    private static bool Worse(Candidate a, Candidate b)
    {
        if (a.Failures != b.Failures)
            return a.Failures > b.Failures;
        return (a.Stats.Lifetime.FirstAttemptFailureRate?.Rate ?? 0) > (b.Stats.Lifetime.FirstAttemptFailureRate?.Rate ?? 0);
    }

    // Ties go to the first in environment-then-target order: only a strictly better one replaces it.
    private static Candidate? First(IEnumerable<Candidate> candidates, Func<Candidate, Candidate, bool> better)
    {
        Candidate? best = null;
        foreach (Candidate candidate in candidates)
        {
            if (best is null || better(candidate, best))
                best = candidate;
        }

        return best;
    }

    private sealed record Candidate(TestBaseline Baseline, BaselineStats Stats)
    {
        public bool HasConfidence => Stats.Lifetime.Confidence is not null;

        public long Failures => Stats.Lifetime.FirstAttemptFailures;
    }
}
