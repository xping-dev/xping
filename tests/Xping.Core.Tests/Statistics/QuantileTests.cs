// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Statistics;

namespace Xping.Core.Tests.Statistics;

public sealed class QuantileTests
{
    [Fact]
    public void TheInterpolatedMedianOfTwoReadingsSitsBetweenThem()
    {
        // Nearest rank would answer 10 here, biasing every even-sized median low.
        Assert.Equal(15, Quantile.Interpolated([10, 20], 0.50));
    }

    [Theory]
    [InlineData(2, 15)]      // 10 20                -> between the two
    [InlineData(3, 20)]      // 10 20 30             -> the middle reading
    [InlineData(4, 25)]      // 10 20 30 40          -> between the two middles
    [InlineData(5, 30)]      // 10 20 30 40 50       -> the middle reading
    [InlineData(6, 35)]      // 10 20 30 40 50 60    -> between the two middles
    public void TheInterpolatedMedianHasNoPreferenceBetweenOddAndEvenCounts(int count, double expected)
    {
        double[] sorted = [.. Enumerable.Range(1, count).Select(i => (double)(i * 10))];

        Assert.Equal(expected, Quantile.Interpolated(sorted, 0.50));
    }

    [Fact]
    public void TheInterpolatedQuantileSpansTheWholeSampleFromZeroToOne()
    {
        double[] sorted = [10, 20, 30, 40];

        Assert.Equal(10, Quantile.Interpolated(sorted, 0.00));
        Assert.Equal(40, Quantile.Interpolated(sorted, 1.00));
    }

    [Fact]
    public void TheInterpolatedQuartilesOfAFourReadingSampleFallBetweenReadings()
    {
        // Position (n - 1) * q, so 0.75 and 2.25 of 0..3. This is the property RobustDispersion
        // needs: nearest-rank quartiles jump a whole reading as the count crosses a multiple of
        // four, which put a cycle into its correction factors.
        double[] sorted = [10, 20, 30, 40];

        Assert.Equal(17.5, Quantile.Interpolated(sorted, 0.25));
        Assert.Equal(32.5, Quantile.Interpolated(sorted, 0.75));
    }

    [Fact]
    public void TheInterpolatedQuantileOfASingleReadingIsThatReading()
    {
        Assert.Equal(42, Quantile.Interpolated([42], 0.50));
        Assert.Equal(42, Quantile.Interpolated([42], 0.95));
    }

    [Fact]
    public void TheInterpolatedQuantileOfNothingIsZero()
    {
        // Not an exception: a slice may legitimately hold no reading, and zero means "no reading".
        Assert.Equal(0, Quantile.Interpolated([], 0.50));
    }

    [Fact]
    public void TheInterpolatedQuantileIsReproducibleReadingForReading()
    {
        // Interpolation performs the same IEEE operations in the same order on the same sorted
        // readings, so it answers to the bit.
        double[] sorted = [1.1, 2.7, 3.3, 5.9, 8.2, 13.4];

        Assert.Equal(Quantile.Interpolated(sorted, 0.37), Quantile.Interpolated(sorted, 0.37));
    }
}
