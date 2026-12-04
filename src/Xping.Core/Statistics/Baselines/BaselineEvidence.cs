// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Findings;
using static Xping.Core.Statistics.Baselines.BaselineText;

namespace Xping.Core.Statistics.Baselines;

/// <summary>
/// The shared <c>history</c> evidence kinds (Spec 025 §8): their <c>data</c> keys and text. Each
/// builder returns null below the floor (§7), so a rule can't cite what history doesn't support.
/// </summary>
public static class BaselineEvidence
{
    /// <summary>The lifetime failure kind.</summary>
    public const string FailureHistoryKind = "failureHistory";

    /// <summary>The window failure kind.</summary>
    public const string RecentFailuresKind = "recentFailures";

    /// <summary>The window duration kind.</summary>
    public const string DurationBaselineKind = "durationBaseline";

    // A shorter streak says little next to the failure count before it.
    private const long MinimumStreak = 5;

    /// <summary>
    /// Lifetime failures (§8.1): "0 failures in 380 runs on `main`." or "23 of 380 runs on `main`
    /// failed first time (6.1 %); 20 passed on retry."
    /// </summary>
    /// <param name="stats">The statistics.</param>
    /// <param name="branch">The branch the history is from, <see cref="Rules.Inputs.IBaselineSource.Branch"/>.</param>
    /// <returns>The evidence; null below the floor.</returns>
    public static Evidence? FailureHistory(BaselineStats stats, string branch)
    {
        ArgumentNullException.ThrowIfNull(stats);
        ArgumentNullException.ThrowIfNull(branch);
        FailureStats lifetime = stats.Lifetime;
        if (lifetime.Confidence is null)
            return null;

        Dictionary<string, EvidenceValue> data = FailureData(stats, lifetime);
        data["runsSinceLastFailure"] = EvidenceValue.Of(stats.RunsSinceLastFailure);
        if (stats.LastFailure is { } lastFailure)
        {
            data["lastFailure"] = EvidenceValue.Of(
                lastFailure.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        }

        string text = FailurePhrase(stats, branch);
        if (lifetime.FirstAttemptFailures == 0)
        {
            text += ".";
        }
        else
        {
            text += $"; {Count(lifetime.FlakyRuns)} passed on retry";
            // Cases have no one streak to state: the combined one is only the smallest.
            if (stats.Cases == 1
                && stats.RunsSinceLastFailure >= MinimumStreak
                && stats.RunsSinceLastFailure < lifetime.Runs)
            {
                text += $"; none in the last {Count(stats.RunsSinceLastFailure)}";
            }

            text += ".";
        }

        return new Evidence(FailureHistoryKind, EvidenceSource.History, data, FindingText.Sentence(text));
    }

    /// <summary>
    /// The first clause of <see cref="FailureHistory"/>'s text without its final period: "0
    /// failures in 380 runs on `main`" or "23 of 380 runs on `main` failed first time (6.1 %)".
    /// Rules quote it in a message (Spec 030 §9.3); the retry and streak clauses stay in the item.
    /// </summary>
    /// <param name="stats">The statistics.</param>
    /// <param name="branch">The branch the history is from.</param>
    /// <returns>The phrase.</returns>
    internal static string FailurePhrase(BaselineStats stats, string branch)
    {
        FailureStats lifetime = stats.Lifetime;
        string over = Over(stats, lifetime, branch, recent: false);
        return lifetime.FirstAttemptFailures == 0 ? $"0 failures in {over}" : FirstTime(lifetime, over);
    }

    /// <summary>
    /// Window failures (§8.2): "6 of the last 100 runs on `main` failed first time (6 %); 5 passed on
    /// retry." or "0 failures in the last 100 runs on `main`."
    /// </summary>
    /// <param name="stats">The statistics.</param>
    /// <param name="branch">The branch the history is from, <see cref="Rules.Inputs.IBaselineSource.Branch"/>.</param>
    /// <returns>The evidence; null below the floor.</returns>
    public static Evidence? RecentFailures(BaselineStats stats, string branch)
    {
        ArgumentNullException.ThrowIfNull(stats);
        ArgumentNullException.ThrowIfNull(branch);
        FailureStats recent = stats.Recent;
        if (recent.Confidence is null)
            return null;

        Dictionary<string, EvidenceValue> data = FailureData(stats, recent);
        data["trailingFinalFailures"] = EvidenceValue.Of((long)stats.TrailingFinalFailures);

        string over = Over(stats, recent, branch, recent: true);
        string text;
        if (recent.FirstAttemptFailures == 0)
        {
            text = $"0 failures in {over}.";
        }
        else
        {
            text = Failed(recent, over);
            // One failure at the end is any flaky test's bad luck; two in a row is a broken test.
            if (stats.TrailingFinalFailures >= 2)
                text += $"; the last {Count(stats.TrailingFinalFailures)} failed";
            text += ".";
        }

        return new Evidence(RecentFailuresKind, EvidenceSource.History, data, FindingText.Sentence(text));
    }

    /// <summary>
    /// Window durations (§8.3): "p99 236 ms over the last 100 of 412 runs on `main`."
    /// </summary>
    /// <param name="stats">The statistics.</param>
    /// <param name="quantile">The quantile the text cites; <c>data</c> holds all three.</param>
    /// <param name="branch">The branch the history is from, <see cref="Rules.Inputs.IBaselineSource.Branch"/>.</param>
    /// <returns>The evidence; null below the floor.</returns>
    public static Evidence? DurationBaseline(BaselineStats stats, DurationQuantile quantile, string branch)
    {
        ArgumentNullException.ThrowIfNull(stats);
        ArgumentNullException.ThrowIfNull(branch);
        (string name, Func<DurationStats, double> value) = quantile switch
        {
            DurationQuantile.P50 => ("p50", (Func<DurationStats, double>)(d => d.P50Ms)),
            DurationQuantile.P95 => ("p95", d => d.P95Ms),
            DurationQuantile.P99 => ("p99", d => d.P99Ms),
            _ => throw new ArgumentOutOfRangeException(nameof(quantile), quantile, "Unknown quantile."),
        };
        if (stats.Durations is not { } durations || durations.Confidence(quantile) is null)
            return null;

        Dictionary<string, EvidenceValue> data = new(StringComparer.Ordinal)
        {
            ["p50Ms"] = EvidenceValue.Of(DataMilliseconds(durations.P50Ms)),
            ["p95Ms"] = EvidenceValue.Of(DataMilliseconds(durations.P95Ms)),
            ["p99Ms"] = EvidenceValue.Of(DataMilliseconds(durations.P99Ms)),
            ["samples"] = EvidenceValue.Of((long)durations.Samples),
            ["window"] = EvidenceValue.Of((long)durations.WindowRuns),
            ["runs"] = EvidenceValue.Of(durations.Runs),
            ["dispersion"] = EvidenceValue.Of(DataDispersion(durations.Dispersion)),
            ["quantile"] = EvidenceValue.Of(name),
        };
        if (stats.Cases > 1)
            data["cases"] = EvidenceValue.Of((long)stats.Cases);

        string variants = stats.Cases > 1 ? $", slowest of {Count(stats.Cases)} variants" : string.Empty;
        string text = $"{name} {Milliseconds(value(durations))} {DurationWindow(durations)} on {FindingText.Name(branch)}{variants}.";
        return new Evidence(DurationBaselineKind, EvidenceSource.History, data, FindingText.Sentence(text));
    }

    // The keys §8.1 and §8.2 share.
    private static Dictionary<string, EvidenceValue> FailureData(BaselineStats stats, FailureStats part)
    {
        Dictionary<string, EvidenceValue> data = new(StringComparer.Ordinal)
        {
            ["runs"] = EvidenceValue.Of(part.Runs),
            ["firstAttemptFailures"] = EvidenceValue.Of(part.FirstAttemptFailures),
            ["finalFailures"] = EvidenceValue.Of(part.FinalFailures),
            ["flakyRuns"] = EvidenceValue.Of(part.FlakyRuns),
        };
        if (part.FirstAttemptFailureRate is { } rate)
        {
            data["rate"] = EvidenceValue.Of(rate.Rate);
            // Case runs aren't independent: an interval over them would claim too much.
            if (stats.Cases == 1)
            {
                data["rateLow"] = EvidenceValue.Of(rate.Low);
                data["rateHigh"] = EvidenceValue.Of(rate.High);
            }
        }

        if (stats.Cases > 1)
        {
            data["caseRuns"] = EvidenceValue.Of(part.Trials);
            data["cases"] = EvidenceValue.Of((long)stats.Cases);
        }

        return data;
    }

    // "380 runs on `main`", "the last 100 runs on `main`", "1900 runs of 5 variants on `main`": the
    // count is the rate's denominator, so for cases it is the case runs.
    private static string Over(BaselineStats stats, FailureStats part, string branch, bool recent)
    {
        string last = recent ? "the last " : string.Empty;
        string variants = stats.Cases > 1 ? $" of {Count(stats.Cases)} variants" : string.Empty;
        return $"{last}{Count(part.Trials)} runs{variants} on {FindingText.Name(branch)}";
    }

    private static string Failed(FailureStats part, string over) =>
        $"{FirstTime(part, over)}; {Count(part.FlakyRuns)} passed on retry";

    private static string FirstTime(FailureStats part, string over) =>
        $"{Count(part.FirstAttemptFailures)} of {over} failed first time "
        + $"({RateText.Percent(part.FirstAttemptFailureRate?.Rate ?? 0)})";
}
