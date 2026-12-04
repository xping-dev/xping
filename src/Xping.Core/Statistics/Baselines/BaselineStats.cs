// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Statistics.Baselines;

/// <summary>
/// The baselines of one environment key and target (Spec 025 §6.2), as <see cref="BaselineStatistics.Group"/>
/// splits them.
/// </summary>
/// <param name="EnvironmentKey">The environment key.</param>
/// <param name="Target">The target; null when the executions had none.</param>
/// <param name="Cases">The group's baselines, sorted by test key, ordinal.</param>
public sealed record BaselineGroup(string EnvironmentKey, string? Target, IReadOnlyList<TestBaseline> Cases);

/// <summary>
/// The numbers rules cite about one baseline, or about the cases of one test in one environment and
/// target (Spec 025 §4).
/// </summary>
/// <param name="EnvironmentKey">The environment key.</param>
/// <param name="Target">The target; null when the executions had none.</param>
/// <param name="Cases">How many baselines were combined; 1 for <see cref="BaselineStatistics.Of"/>.</param>
/// <param name="Lifetime">Failures over the lifetime counters (§5.1).</param>
/// <param name="Recent">Failures over the window (§5.2).</param>
/// <param name="RunsSinceLastFailure">The failure-free streak (§5.1), the smallest across cases.</param>
/// <param name="LastFailure">When the test last failed; null when it never did.</param>
/// <param name="TrailingFinalFailures">The <c>fail</c> samples at the end of the window, the largest across cases.</param>
/// <param name="Durations">Durations from the window (§5.3); null below the floor.</param>
public sealed record BaselineStats(
    string EnvironmentKey,
    string? Target,
    int Cases,
    FailureStats Lifetime,
    FailureStats Recent,
    long RunsSinceLastFailure,
    DateTimeOffset? LastFailure,
    int TrailingFinalFailures,
    DurationStats? Durations);

/// <summary>Failure counts and rates over one part of history (Spec 025 §5.1, §5.2).</summary>
/// <param name="Runs">The confidence denominator: the largest case's runs (§6.1).</param>
/// <param name="Trials">Case runs: the sum over cases; equals <paramref name="Runs"/> for one case.</param>
/// <param name="FirstAttemptFailures">Runs whose first attempt failed: <paramref name="FlakyRuns"/> plus <paramref name="FinalFailures"/>.</param>
/// <param name="FinalFailures">Runs still failing after their retries.</param>
/// <param name="FlakyRuns">Runs that failed first and passed on retry.</param>
/// <param name="FirstAttemptFailureRate">First-attempt failures over trials; null when there are no trials.</param>
/// <param name="FinalFailureRate">Final failures over trials; null when there are no trials.</param>
/// <param name="RecoveryRate">Flaky runs over first-attempt failures; null without failures.</param>
/// <param name="Confidence">How sure the numbers are (§7); null below the floor.</param>
public sealed record FailureStats(
    long Runs,
    long Trials,
    long FirstAttemptFailures,
    long FinalFailures,
    long FlakyRuns,
    RateEstimate? FirstAttemptFailureRate,
    RateEstimate? FinalFailureRate,
    RateEstimate? RecoveryRate,
    HistoryConfidence? Confidence);

/// <summary>A rate and its Wilson 95 % interval (Spec 025 §5.1).</summary>
/// <param name="Events">The events counted.</param>
/// <param name="Trials">The trials they were counted over; never 0.</param>
/// <param name="Rate">Events over trials, in [0, 1].</param>
/// <param name="Low">The interval's lower bound.</param>
/// <param name="High">The interval's upper bound.</param>
public sealed record RateEstimate(long Events, long Trials, double Rate, double Low, double High);

/// <summary>Durations of a test's passing window samples (Spec 025 §5.3).</summary>
/// <param name="Samples">The passing samples used.</param>
/// <param name="P50Ms">The median, in milliseconds.</param>
/// <param name="P95Ms">The 95th percentile, in milliseconds.</param>
/// <param name="P99Ms">The 99th percentile, in milliseconds.</param>
/// <param name="Dispersion">Robust dispersion over the median; 0 when it can't be computed.</param>
/// <param name="CaseKey">The test key of the case the durations come from (§6.1).</param>
/// <param name="WindowRuns">That case's window length.</param>
/// <param name="Runs">That case's lifetime runs.</param>
public sealed record DurationStats(
    int Samples,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double Dispersion,
    string CaseKey,
    int WindowRuns,
    long Runs)
{
    /// <summary>How sure one quantile is (§7).</summary>
    /// <param name="quantile">The quantile cited.</param>
    /// <returns>The confidence; null below the floor.</returns>
    public HistoryConfidence? Confidence(DurationQuantile quantile) =>
        HistoryConfidences.ForDurations(quantile, Samples);
}

/// <summary>A duration quantile a rule cites.</summary>
public enum DurationQuantile
{
    /// <summary>The median.</summary>
    P50,

    /// <summary>The 95th percentile.</summary>
    P95,

    /// <summary>The 99th percentile.</summary>
    P99,
}

/// <summary>How often a failure signature appears among the window's failures (Spec 025 §5.4).</summary>
/// <param name="Matches">Failures whose signature equals the one asked about.</param>
/// <param name="FailuresWithSignature">Failures with any signature.</param>
/// <param name="Failures">The window's <c>fail</c> and <c>flaky</c> samples.</param>
public sealed record SignatureMatches(int Matches, int FailuresWithSignature, int Failures);
