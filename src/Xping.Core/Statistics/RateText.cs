// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;

namespace Xping.Core.Statistics;

/// <summary>
/// Writes a rate as a percentage for people (Spec 025 §8.4): invariant culture, at most one decimal,
/// half away from zero, a trailing <c>.0</c> dropped, a space before <c>%</c>. A non-zero rate never
/// reads "0 %" and a rate below 1 never reads "100 %".
/// </summary>
public static class RateText
{
    /// <summary>A rate in [0, 1] as a percentage: "6 %", "6.1 %", "&lt;0.1 %", "&gt;99.9 %".</summary>
    /// <param name="rate">The rate, in [0, 1].</param>
    /// <returns>The percentage.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The rate is not finite or not in [0, 1].</exception>
    public static string Percent(double rate)
    {
        if (!double.IsFinite(rate) || rate < 0 || rate > 1)
            throw new ArgumentOutOfRangeException(nameof(rate), rate, "A rate is in [0, 1].");

        // Exact ends are said exactly; anything else must not round onto them.
        if (rate == 0)
            return "0 %";
        if (rate == 1)
            return "100 %";

        decimal percent = Math.Round(Decimals.Of(rate) * 100m, 1, MidpointRounding.AwayFromZero);
        if (percent < 0.1m)
            return "<0.1 %";
        if (percent >= 100m)
            return ">99.9 %";
        return percent.ToString("0.#", CultureInfo.InvariantCulture) + " %";
    }
}
