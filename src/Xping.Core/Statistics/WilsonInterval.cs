// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Statistics;

/// <summary>
/// Confidence bounds on a rate observed as a count of successes in a count of trials.
/// </summary>
/// <remarks>
/// <para>
/// A rate over small counts is a ratio whose point estimate says nothing about how many
/// observations are behind it: <c>2/2</c>, <c>5/5</c> and <c>50/50</c> are all 1.00. A lower bound
/// is the same number as the sample grows and a smaller one when it does not, so a threshold on it
/// is only crossed when the evidence carries it.
/// </para>
/// <para>
/// Wilson rather than Wald. The normal approximation has zero width at <c>p̂ = 0</c> and
/// <c>p̂ = 1</c> — it would report <c>2 of 2</c> as a bound of exactly 1.00 — and those two ends are
/// where rates over small counts most often land. Wilson is derived by inverting the score test
/// instead, so it stays inside [0,1] and keeps a sensible width at both extremes.
/// </para>
/// <para>
/// This bounds one rate; it does not correct for how many rates were tested. Three hundred bounds
/// computed side by side are three hundred comparisons, and nothing here charges for that.
/// </para>
/// </remarks>
internal static class WilsonInterval
{
    /// <summary>
    /// Standard normal deviate for a two-sided 95% interval (1.96).
    /// </summary>
    /// <remarks>
    /// The confidence a comparison is made at, not a line a measurement is compared against. 95% is
    /// the convention a reader assumes when a rate is said to be "at least" something.
    /// </remarks>
    public const double ConfidenceZ = 1.96;

    /// <summary>
    /// Lower bound of the Wilson score interval for <paramref name="successes"/> in
    /// <paramref name="trials"/>.
    /// </summary>
    /// <param name="successes">Observations of the behaviour.</param>
    /// <param name="trials">Opportunities to observe it.</param>
    /// <param name="z">Standard normal deviate; defaults to a two-sided 95% interval.</param>
    /// <returns>The bound, in [0,1]; 0 when there were no trials.</returns>
    /// <remarks>
    /// The least the rate can be while still agreeing with what was observed. <c>2/2</c> bounds at
    /// 0.34 and <c>19/20</c> at 0.76: the second is the larger despite the first's higher point
    /// estimate.
    /// </remarks>
    public static double LowerBound(int successes, int trials, double z = ConfidenceZ) =>
        LowerBound((double)successes, trials, z);

    /// <summary>
    /// Lower bound of the Wilson score interval on an effective sample size.
    /// </summary>
    /// <param name="successes">Observations of the behaviour, deflated for clustering.</param>
    /// <param name="trials">Opportunities to observe it, deflated for clustering.</param>
    /// <param name="z">Standard normal deviate; defaults to a two-sided 95% interval.</param>
    /// <returns>The bound, in [0,1]; 0 when there were no trials.</returns>
    /// <remarks>
    /// Fractional rather than whole counts, because a caller whose observations are correlated has to
    /// divide both by a design effect and the result is not an integer. Rounding them back would put
    /// an error of up to half an observation into a denominator that is often only five, which is
    /// large enough to move the bound across a threshold, and non-monotonically. The formula never
    /// needed the counts to be whole.
    /// </remarks>
    public static double LowerBound(double successes, double trials, double z = ConfidenceZ)
    {
        if (trials <= 0)
            return 0;

        double p = Proportion(successes, trials);
        double z2 = z * z;
        double centre = p + (z2 / (2.0 * trials));
        double margin = z * Math.Sqrt((p * (1 - p) / trials) + (z2 / (4.0 * trials * trials)));

        return Math.Clamp((centre - margin) / (1 + (z2 / trials)), 0.0, 1.0);
    }

    /// <summary>
    /// Upper bound of the Wilson score interval for <paramref name="successes"/> in
    /// <paramref name="trials"/>.
    /// </summary>
    /// <param name="successes">Observations of the behaviour.</param>
    /// <param name="trials">Opportunities to observe it.</param>
    /// <param name="z">Standard normal deviate; defaults to a two-sided 95% interval.</param>
    /// <returns>The bound, in [0,1]; 1 when there were no trials.</returns>
    /// <remarks>
    /// <para>
    /// The most the rate can be while still agreeing with what was observed: the other end of the
    /// interval <see cref="LowerBound(int, int, double)"/> opens.
    /// </para>
    /// <para>
    /// The empty case is 1 rather than 0, which is the opposite of <see cref="LowerBound(int, int, double)"/> and the
    /// only value that is not a claim. Having observed nothing, the least the proportion can be is
    /// zero and the most it can be is one; returning 0 here would assert that a behaviour never
    /// observed also cannot happen.
    /// </para>
    /// </remarks>
    public static double UpperBound(int successes, int trials, double z = ConfidenceZ) =>
        UpperBound((double)successes, trials, z);

    /// <summary>
    /// Upper bound of the Wilson score interval on an effective sample size.
    /// </summary>
    /// <param name="successes">Observations of the behaviour, deflated for clustering.</param>
    /// <param name="trials">Opportunities to observe it, deflated for clustering.</param>
    /// <param name="z">Standard normal deviate; defaults to a two-sided 95% interval.</param>
    /// <returns>The bound, in [0,1]; 1 when there were no trials.</returns>
    public static double UpperBound(double successes, double trials, double z = ConfidenceZ)
    {
        if (trials <= 0)
            return 1;

        double p = Proportion(successes, trials);
        double z2 = z * z;
        double centre = p + (z2 / (2.0 * trials));
        double margin = z * Math.Sqrt((p * (1 - p) / trials) + (z2 / (4.0 * trials * trials)));

        return Math.Clamp((centre + margin) / (1 + (z2 / trials)), 0.0, 1.0);
    }

    /// <summary>
    /// Divides one count by another, keeping the result a proportion.
    /// </summary>
    /// <remarks>
    /// The clamp is a guard, not an expectation: a caller counts a subset of its own denominator.
    /// Without it a count that exceeded its denominator would make <c>p * (1 - p)</c> negative and
    /// the square root NaN, and NaN survives <see cref="Math.Clamp(double, double, double)"/> and
    /// fails every comparison, so a threshold on the bound would silently never be crossed rather
    /// than fail. A statistic that cannot be computed should be visibly wrong or safely bounded, and
    /// bounded is the cheaper of the two here.
    /// </remarks>
    private static double Proportion(double successes, double trials) =>
        Math.Clamp(successes / trials, 0.0, 1.0);
}
