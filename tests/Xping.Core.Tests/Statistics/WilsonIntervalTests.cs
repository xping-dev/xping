// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Statistics;

namespace Xping.Core.Tests.Statistics;

public sealed class WilsonIntervalTests
{
    [Theory]
    [InlineData(1, 1, 0.207)]
    [InlineData(2, 2, 0.342)]
    [InlineData(5, 5, 0.566)]
    [InlineData(20, 20, 0.839)]
    [InlineData(19, 20, 0.764)]
    [InlineData(10, 20, 0.299)]
    [InlineData(20, 40, 0.352)]
    [InlineData(3, 17, 0.062)]
    public void TheLowerBoundMatchesTheWilsonScoreInterval(int successes, int trials, double expected)
    {
        Assert.Equal(expected, WilsonInterval.LowerBound(successes, trials), 3);
    }

    [Fact]
    public void NoTrialsBoundToTheWholeRangeRatherThanToNaN()
    {
        // Having observed nothing, the proportion is somewhere in [0,1] and the interval says so.
        // An upper bound of 0 would assert that a behaviour never observed also cannot happen.
        Assert.Equal(0, WilsonInterval.LowerBound(0, 0));
        Assert.Equal(1, WilsonInterval.UpperBound(0, 0));
    }

    [Fact]
    public void NegativeTrialsBoundTheSameWayAsNoneRatherThanThrowing()
    {
        Assert.Equal(0, WilsonInterval.LowerBound(0, -1));
        Assert.Equal(1, WilsonInterval.UpperBound(0, -1));
    }

    [Fact]
    public void MoreSuccessesThanTrialsBoundsRatherThanReturningNaN()
    {
        // NaN survives Math.Clamp and fails every comparison, so a statistic that could not be
        // computed would silently never cross a threshold.
        Assert.Equal(1.0, WilsonInterval.UpperBound(7, 5));
        Assert.False(double.IsNaN(WilsonInterval.LowerBound(7, 5)));
    }

    [Fact]
    public void ABehaviourNeverObservedBoundsToZero()
    {
        Assert.Equal(0, WilsonInterval.LowerBound(0, 40));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 17)]
    [InlineData(19, 20)]
    [InlineData(400, 1000)]
    public void TheBoundNeverExceedsThePointEstimateAndTheIntervalNeverInverts(int successes, int trials)
    {
        double point = (double)successes / trials;
        double lower = WilsonInterval.LowerBound(successes, trials);
        double upper = WilsonInterval.UpperBound(successes, trials);

        Assert.True(lower <= point, $"{lower} <= {point}");
        Assert.True(point <= upper, $"{point} <= {upper}");
        Assert.InRange(lower, 0.0, 1.0);
        Assert.InRange(upper, 0.0, 1.0);
    }

    /// <summary>
    /// The same observed rate, measured more often, is a stronger claim.
    /// </summary>
    [Fact]
    public void TheBoundRisesWithTheSampleAtAFixedRate()
    {
        double[] bounds =
        [
            WilsonInterval.LowerBound(1, 2),
            WilsonInterval.LowerBound(5, 10),
            WilsonInterval.LowerBound(10, 20),
            WilsonInterval.LowerBound(20, 40),
            WilsonInterval.LowerBound(500, 1000)
        ];

        for (int i = 1; i < bounds.Length; i++)
            Assert.True(bounds[i] > bounds[i - 1], $"{bounds[i]} > {bounds[i - 1]}");
    }

    [Fact]
    public void TheBoundConvergesOnTheRateItBounds()
    {
        Assert.Equal(0.5, WilsonInterval.LowerBound(50_000, 100_000), 2);
    }
}
