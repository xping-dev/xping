// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;

namespace Xping.Core.Statistics;

/// <summary>Half-away-from-zero rounding of doubles as they are written, not as their binary value.</summary>
internal static class Decimals
{
    // Past this, a double has no fractional digits to round, and decimal's range is near.
    private const double Exact = 1e15;

    /// <summary>
    /// The double's shortest round-trip form as a decimal, so 1.005 rounds like the "1.005" a reader
    /// sees, not like its binary value 1.00499999999999989. Only for magnitudes below 10^15.
    /// </summary>
    public static decimal Of(double value) =>
        decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>Rounds a finite double to <paramref name="digits"/> decimals, half away from zero.</summary>
    public static double Round(double value, int digits) =>
        Math.Abs(value) < Exact
            ? (double)Math.Round(Of(value), digits, MidpointRounding.AwayFromZero)
            : value;
}
