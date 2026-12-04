// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics.Baselines;
using static Xping.Core.Tests.Statistics.Baselines.BaselineFixtures;

namespace Xping.Core.Tests.Statistics.Baselines;

public sealed class HistoryConfidencesTests
{
    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, null)]
    [InlineData(4, null)]
    [InlineData(5, HistoryConfidenceLevel.Low)]
    [InlineData(29, HistoryConfidenceLevel.Low)]
    [InlineData(30, HistoryConfidenceLevel.Medium)]
    [InlineData(99, HistoryConfidenceLevel.Medium)]
    [InlineData(100, HistoryConfidenceLevel.High)]
    public void RunThresholdsAreFiveThirtyAndOneHundred(long runs, HistoryConfidenceLevel? level)
    {
        HistoryConfidence? confidence = HistoryConfidences.ForRuns(runs);

        Assert.Equal(level, confidence?.Level);
        if (confidence is not null)
            Assert.Equal(runs, confidence.Runs);
    }

    [Fact]
    public void ALongSampleIsClampedToIntMax()
    {
        HistoryConfidence confidence = HistoryConfidences.ForRuns(5L * int.MaxValue)!;

        Assert.Equal(int.MaxValue, confidence.Runs);
        Assert.Equal(HistoryConfidenceLevel.High, confidence.Level);
    }

    [Theory]
    [InlineData(DurationQuantile.P50, 4, null)]
    [InlineData(DurationQuantile.P50, 5, HistoryConfidenceLevel.Low)]
    [InlineData(DurationQuantile.P50, 19, HistoryConfidenceLevel.Low)]
    [InlineData(DurationQuantile.P50, 20, HistoryConfidenceLevel.Medium)]
    [InlineData(DurationQuantile.P95, 49, HistoryConfidenceLevel.Medium)]
    [InlineData(DurationQuantile.P95, 50, HistoryConfidenceLevel.High)]
    [InlineData(DurationQuantile.P99, 4, null)]
    [InlineData(DurationQuantile.P99, 5, HistoryConfidenceLevel.Low)]
    [InlineData(DurationQuantile.P99, 49, HistoryConfidenceLevel.Low)]
    [InlineData(DurationQuantile.P99, 50, HistoryConfidenceLevel.Medium)]
    [InlineData(DurationQuantile.P99, 89, HistoryConfidenceLevel.Medium)]
    [InlineData(DurationQuantile.P99, 90, HistoryConfidenceLevel.High)]
    public void DurationThresholdsDependOnTheQuantile(DurationQuantile quantile, int samples, HistoryConfidenceLevel? level)
    {
        HistoryConfidence? confidence = HistoryConfidences.ForDurations(quantile, samples);

        Assert.Equal(level, confidence?.Level);
        if (confidence is not null)
            Assert.Equal(samples, confidence.Runs);
    }

    [Fact]
    public void ConfidenceFollowsTheWindowNotTheLifetime()
    {
        TestBaseline baseline = Baseline(
            [.. Passes(40, 100), .. Enumerable.Repeat(Flaky(), 60)],
            runs: 5_000, flakyRuns: 900, runsSinceLastFailure: 0);

        BaselineStats stats = BaselineStatistics.Of(baseline);

        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.High, 5_000), stats.Lifetime.Confidence);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Low, 40), stats.Durations!.Confidence(DurationQuantile.P99));
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Medium, 40), stats.Durations.Confidence(DurationQuantile.P50));
    }

    [Fact]
    public void CombinedCasesNeverRaiseConfidence()
    {
        TestBaseline[] cases =
        [
            .. Enumerable.Range(0, 5).Select(i => Baseline(Passes(40, 10 + i), runs: 60, key: $"T({i})")),
        ];

        BaselineStats stats = BaselineStatistics.Combine(cases);

        Assert.Equal(300, stats.Lifetime.Trials);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Medium, 60), stats.Lifetime.Confidence);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Medium, 40), stats.Recent.Confidence);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Low, 40), stats.Durations!.Confidence(DurationQuantile.P99));
    }

    [Fact]
    public void WeakestPicksTheLowestLevelThenTheSmallestSample()
    {
        HistoryConfidence highSmall = new(HistoryConfidenceLevel.High, 100);
        HistoryConfidence mediumBig = new(HistoryConfidenceLevel.Medium, 90);
        HistoryConfidence mediumSmall = new(HistoryConfidenceLevel.Medium, 40);

        Assert.Same(mediumSmall, HistoryConfidences.Weakest([highSmall, mediumBig, null, mediumSmall]));
        Assert.Same(highSmall, HistoryConfidences.Weakest([null, highSmall]));
        Assert.Null(HistoryConfidences.Weakest([null, null]));
        Assert.Null(HistoryConfidences.Weakest([]));
    }
}
