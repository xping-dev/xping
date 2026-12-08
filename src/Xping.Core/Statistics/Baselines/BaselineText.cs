// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;

namespace Xping.Core.Statistics.Baselines;

/// <summary>Numbers in history evidence (Spec 025 §8.4). Rates are <see cref="RateText"/>'s.</summary>
internal static class BaselineText
{
    /// <summary>A count, invariant, no grouping separators.</summary>
    public static string Count(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A duration for text: below 10 ms (after rounding to 0.1) with one decimal, a trailing <c>.0</c>
    /// dropped; otherwise the original value rounded once to whole milliseconds.
    /// </summary>
    public static string Milliseconds(double ms)
    {
        double tenths = Decimals.Round(ms, 1);
        if (tenths < 10)
            return tenths.ToString("0.#", CultureInfo.InvariantCulture) + " ms";

        // Rounding the tenths again would turn 10.45 into 10.5 into 11: round the original once.
        return Decimals.Round(ms, 0).ToString("0", CultureInfo.InvariantCulture) + " ms";
    }

    /// <summary>
    /// The window part of a duration phrase (§8.3), without the branch: "over the last 100 of 412
    /// runs", "over 12 passing of the last 100 runs". Shared with rules that cite a quantile in their
    /// own message (Spec 029 §9.3).
    /// </summary>
    public static string DurationWindow(DurationStats durations)
    {
        string passing = durations.Samples < durations.WindowRuns ? $"{Count(durations.Samples)} passing of " : string.Empty;
        string of = durations.Runs > durations.WindowRuns ? $" of {Count(durations.Runs)}" : string.Empty;
        return $"over {passing}the last {Count(durations.WindowRuns)}{of} runs";
    }

    /// <summary>A duration for <c>data</c>: to 0.01 ms, half away from zero (§2).</summary>
    public static double DataMilliseconds(double ms) => Decimals.Round(ms, 2);

    /// <summary>A dispersion for <c>data</c>: to 0.01 (§2).</summary>
    public static double DataDispersion(double dispersion) => Decimals.Round(dispersion, 2);
}
