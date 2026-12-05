// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Statistics;

/// <summary>
/// Reads a quantile of a sorted sample of a continuous quantity.
/// </summary>
/// <remarks>
/// <para>
/// For continuous quantities only. A duration can take any value between two readings: the
/// midpoint between 10ms and 20ms is a duration a run could have taken. An attempt count cannot,
/// and an interpolated quantile of one would be a value the thing counted never takes.
/// </para>
/// <para>
/// Requires an already-sorted sample. Sorting inside would hide an allocation and a sort in what
/// reads as an accessor, repeated for every quantile read off the same list.
/// </para>
/// </remarks>
internal static class Quantile
{
    /// <summary>
    /// Reads a quantile by linear interpolation between the two nearest ranks — the "R-7" definition
    /// that <c>PERCENTILE</c> and NumPy's default both use.
    /// </summary>
    /// <param name="sorted">Readings in ascending order.</param>
    /// <param name="quantile">The quantile to read, in [0,1].</param>
    /// <returns>The interpolated reading, or zero when there are none.</returns>
    /// <remarks>
    /// <para>
    /// For continuous quantities. Nearest rank returns the <i>lower</i> of the two central readings
    /// at every even count — index 1 of four, index 2 of six, index 4 of ten — so a median read that
    /// way is biased low on half of all sample sizes, and the bias does not cancel between two arms
    /// of different sizes. Interpolation has no such preference: it is the same estimator whatever
    /// the count is parity-wise, which is what makes a figure comparable against another figure.
    /// </para>
    /// <para>
    /// Deterministic, which is what the alternative is usually defended on: the same sorted readings
    /// give the same IEEE operations in the same order and therefore the same bits, on every run and
    /// every machine. What it gives up is that the answer is no longer a reading anybody observed,
    /// and that only costs something where the reader is meant to go and find the run it came from.
    /// </para>
    /// <para>
    /// Zero on an empty sample rather than an exception, because the callers ask for a quantile of a
    /// set that may legitimately be empty — a run that normalised nothing — and treat zero as
    /// "no reading", declining the gate behind it.
    /// </para>
    /// </remarks>
    internal static double Interpolated(IReadOnlyList<double> sorted, double quantile)
    {
        if (sorted.Count == 0)
            return 0;

        if (sorted.Count == 1)
            return sorted[0];

        double position = quantile * (sorted.Count - 1);
        int lower = (int)Math.Floor(position);
        int upper = Math.Min(lower + 1, sorted.Count - 1);

        return sorted[lower] + ((position - lower) * (sorted[upper] - sorted[lower]));
    }
}
