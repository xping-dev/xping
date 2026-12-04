// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Statistics.Baselines;

/// <summary>
/// The fixed confidence thresholds (Spec 025 §7). Not configurable; documented in
/// <c>docs/reference/baselines.md</c>.
/// </summary>
public static class HistoryConfidences
{
    /// <summary>Below this many runs or samples, history isn't cited (pre-spec §11.9).</summary>
    public const int Floor = 5;

    /// <summary>The confidence of a failure count or rate, or the failure-free streak.</summary>
    /// <param name="runs">The runs behind the number.</param>
    /// <returns>The confidence; null below the floor.</returns>
    public static HistoryConfidence? ForRuns(long runs) => Level(runs, 30, 100);

    /// <summary>The confidence of a duration quantile.</summary>
    /// <param name="quantile">The quantile cited.</param>
    /// <param name="samples">The passing samples it came from.</param>
    /// <returns>The confidence; null below the floor.</returns>
    public static HistoryConfidence? ForDurations(DurationQuantile quantile, int samples) => quantile switch
    {
        DurationQuantile.P50 or DurationQuantile.P95 => Level(samples, 20, 50),
        // A p99 needs samples above it: from a window of 100 it is high only when nearly all passed.
        DurationQuantile.P99 => Level(samples, 50, 90),
        _ => throw new ArgumentOutOfRangeException(nameof(quantile), quantile, "Unknown quantile."),
    };

    /// <summary>
    /// The weakest of the confidences a finding cites: the lowest level, then the smallest sample.
    /// </summary>
    /// <param name="confidences">The confidences; nulls are items not cited and are skipped.</param>
    /// <returns>The weakest; null when all are null.</returns>
    public static HistoryConfidence? Weakest(IEnumerable<HistoryConfidence?> confidences)
    {
        ArgumentNullException.ThrowIfNull(confidences);

        HistoryConfidence? weakest = null;
        foreach (HistoryConfidence? confidence in confidences)
        {
            if (confidence is null)
                continue;
            if (weakest is null
                || confidence.Level < weakest.Level
                || (confidence.Level == weakest.Level && confidence.Runs < weakest.Runs))
            {
                weakest = confidence;
            }
        }

        return weakest;
    }

    private static HistoryConfidence? Level(long n, int medium, int high)
    {
        if (n < Floor)
            return null;

        // HistoryConfidence.Runs is an int and its constructor doesn't clamp (§4).
        int runs = (int)Math.Min(n, int.MaxValue);
        HistoryConfidenceLevel level = n >= high ? HistoryConfidenceLevel.High
            : n >= medium ? HistoryConfidenceLevel.Medium
            : HistoryConfidenceLevel.Low;
        return new HistoryConfidence(level, runs);
    }
}
