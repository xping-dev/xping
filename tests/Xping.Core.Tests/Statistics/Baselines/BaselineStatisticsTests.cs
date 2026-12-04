// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics;
using Xping.Core.Statistics.Baselines;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Statistics.Baselines.BaselineFixtures;

namespace Xping.Core.Tests.Statistics.Baselines;

public sealed class BaselineStatisticsTests
{
    // ---------------------------------------------------------------------------------------
    // Measures (§5)
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void FirstAttemptFailuresAreFlakyPlusFinal()
    {
        BaselineStats stats = BaselineStatistics.Of(
            Baseline(Passes(10), runs: 200, flakyRuns: 7, finalFailures: 3, runsSinceLastFailure: 10));

        Assert.Equal(10, stats.Lifetime.FirstAttemptFailures);
        Assert.Equal(7, stats.Lifetime.FlakyRuns);
        Assert.Equal(3, stats.Lifetime.FinalFailures);
        Assert.Equal(0.05, stats.Lifetime.FirstAttemptFailureRate!.Rate, 12);
        Assert.Equal(0.015, stats.Lifetime.FinalFailureRate!.Rate, 12);
        Assert.Equal(0.7, stats.Lifetime.RecoveryRate!.Rate, 12);
    }

    [Fact]
    public void NinetyFourPassesAndSixFlakyAreSixPercentFlakyAndNeverBroken()
    {
        BaselineSample[] window = [.. Passes(47), .. Enumerable.Repeat(Flaky(), 6), .. Passes(47)];
        BaselineStats stats = BaselineStatistics.Of(Baseline(window, flakyRuns: 6, runsSinceLastFailure: 47));

        foreach (FailureStats part in new[] { stats.Lifetime, stats.Recent })
        {
            Assert.Equal(100, part.Runs);
            Assert.Equal(0.06, part.FirstAttemptFailureRate!.Rate, 12);
            Assert.Equal(0, part.FinalFailureRate!.Rate);
            Assert.Equal(1, part.RecoveryRate!.Rate);
        }

        Assert.Equal(0, stats.TrailingFinalFailures);
    }

    [Fact]
    public void SixFlakyIn380IsNotZeroFailures()
    {
        BaselineStats stats = BaselineStatistics.Of(
            Baseline(Passes(100), runs: 380, flakyRuns: 6, runsSinceLastFailure: 200));

        Assert.Equal(380, stats.Lifetime.Runs);
        Assert.Equal(6, stats.Lifetime.FirstAttemptFailures);
        Assert.True(stats.Lifetime.FirstAttemptFailureRate!.Rate > 0);
        Assert.Equal(0, stats.Recent.FirstAttemptFailures);
    }

    [Theory]
    [InlineData(0, 100, 0.0, 0.0370)]
    [InlineData(6, 100, 0.0278, 0.1248)]
    [InlineData(100, 100, 0.9630, 1.0)]
    [InlineData(1, 1, 0.2065, 1.0)]
    public void TheWilsonIntervalMatchesKnownValues(int failures, int runs, double low, double high)
    {
        BaselineSample[] window = [.. Enumerable.Repeat(Fail(), failures), .. Passes(runs - failures)];

        RateEstimate rate = BaselineStatistics.Of(Baseline(window, finalFailures: failures)).Recent.FirstAttemptFailureRate!;

        Assert.Equal(failures, rate.Events);
        Assert.Equal(runs, rate.Trials);
        Assert.Equal(low, rate.Low, 4);
        Assert.Equal(high, rate.High, 4);
        Assert.InRange(rate.Rate, rate.Low, rate.High);
    }

    [Fact]
    public void NoTrialsGiveNoRate()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline([], runs: 0));

        Assert.Null(stats.Lifetime.FirstAttemptFailureRate);
        Assert.Null(stats.Lifetime.FinalFailureRate);
        Assert.Null(stats.Recent.FirstAttemptFailureRate);
        Assert.Null(stats.Lifetime.Confidence);
    }

    [Fact]
    public void NoFailuresGiveNoRecoveryRate()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(50), runs: 300));

        Assert.Null(stats.Lifetime.RecoveryRate);
        Assert.Null(stats.Recent.RecoveryRate);
        Assert.Equal(0, stats.Lifetime.FirstAttemptFailureRate!.Rate);
    }

    [Fact]
    public void TheStreakIsCopiedFromTheCounters()
    {
        DateTimeOffset last = FirstSeen.AddDays(40);

        BaselineStats stats = BaselineStatistics.Of(
            Baseline(Passes(100), runs: 450, flakyRuns: 2, runsSinceLastFailure: 300, lastFailure: last));

        Assert.Equal(300, stats.RunsSinceLastFailure);
        Assert.Equal(last, stats.LastFailure);
    }

    [Fact]
    public void TrailingFinalFailuresCountFromTheNewestSample()
    {
        BaselineSample[] window = [Pass(), Fail(), Fail(), Pass(), Fail(), Fail(), Fail()];

        BaselineStats stats = BaselineStatistics.Of(Baseline(window, finalFailures: 5, runsSinceLastFailure: 0));

        Assert.Equal(3, stats.TrailingFinalFailures);
    }

    [Fact]
    public void OnlyPassingSamplesAreDurations()
    {
        BaselineSample[] window = [.. PassesOf(10, 20, 30, 40, 50), Flaky(5_000), Fail(), Pass(null)];

        DurationStats durations = BaselineStatistics.Of(Baseline(window, flakyRuns: 1, finalFailures: 1, runsSinceLastFailure: 1)).Durations!;

        Assert.Equal(5, durations.Samples);
        Assert.Equal(8, durations.WindowRuns);
        Assert.True(durations.P99Ms <= 50);
    }

    [Fact]
    public void FewerThanFiveSamplesGiveNoDurations()
    {
        BaselineSample[] window = [.. PassesOf(10, 20, 30, 40), Flaky(50), Flaky(60)];

        Assert.Null(BaselineStatistics.Of(Baseline(window, flakyRuns: 2, runsSinceLastFailure: 0)).Durations);
    }

    [Fact]
    public void QuantilesAreInterpolatedR7()
    {
        // numpy.quantile([10, 20, ..., 100], [0.5, 0.95, 0.99]) == [55, 95.5, 99.1]
        BaselineSample[] window = PassesOf(70, 10, 100, 40, 20, 90, 60, 30, 80, 50);

        DurationStats durations = BaselineStatistics.Of(Baseline(window)).Durations!;

        Assert.Equal(55, durations.P50Ms, 9);
        Assert.Equal(95.5, durations.P95Ms, 9);
        Assert.Equal(99.1, durations.P99Ms, 9);
    }

    [Fact]
    public void TheMedianIsTheR7Midpoint()
    {
        DurationStats durations = BaselineStatistics.Of(Baseline(PassesOf(1, 2, 3, 4, 10, 20))).Durations!;

        Assert.Equal(3.5, durations.P50Ms);
    }

    [Fact]
    public void DispersionUsesRobustDispersion()
    {
        double[] samples = [12, 15, 11, 30, 14, 13, 16, 12];

        DurationStats durations = BaselineStatistics.Of(Baseline(PassesOf(samples))).Durations!;

        Assert.Equal(RobustDispersion.Of(samples), durations.Dispersion);
        Assert.True(durations.Dispersion > 0);
    }

    [Fact]
    public void SignaturesMatchOnVersionDialectAndHash()
    {
        BaselineSample[] window =
        [
            Fail(SignatureA), Flaky(signature: SignatureA), Fail(Signature("ffffffffffffffff")), Fail(),
            new BaselineSample(RunOutcome.Pass, 10, 1, SignatureA),
        ];

        SignatureMatches matches = BaselineStatistics.MatchSignature(Baseline(window, finalFailures: 3, flakyRuns: 1), SignatureA);

        Assert.Equal(new SignatureMatches(Matches: 2, FailuresWithSignature: 3, Failures: 4), matches);
    }

    [Fact]
    public void ADifferentVersionOrDialectNeverMatches()
    {
        BaselineSample[] window =
        [
            Fail(Signature(SignatureA.Hash, version: 2)),
            Fail(Signature(SignatureA.Hash, dialect: SignatureDialect.Jvm)),
        ];

        SignatureMatches matches = BaselineStatistics.MatchSignature(Baseline(window, finalFailures: 2), SignatureA);

        Assert.Equal(new SignatureMatches(0, 2, 2), matches);
    }

    [Fact]
    public void QualityDoesNotMatter()
    {
        BaselineSample[] window = [Fail(Signature(SignatureA.Hash, quality: SignatureQuality.Degraded))];

        Assert.Equal(1, BaselineStatistics.MatchSignature(Baseline(window, finalFailures: 1), SignatureA).Matches);
    }

    // ---------------------------------------------------------------------------------------
    // Combining (§6)
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void OneCaseCombinedEqualsOf()
    {
        TestBaseline baseline = Baseline([.. Passes(20), Flaky(), Fail()], runs: 120, flakyRuns: 3, finalFailures: 2, runsSinceLastFailure: 0);

        Assert.Equal(BaselineStatistics.Of(baseline), BaselineStatistics.Combine([baseline]));
    }

    [Fact]
    public void CasesSumCountersButRunsIsTheLargestCase()
    {
        TestBaseline a = Baseline(Passes(100), runs: 380, flakyRuns: 3, runsSinceLastFailure: 200, key: "T(a)");
        TestBaseline b = Baseline([.. Passes(49), Fail()], runs: 200, finalFailures: 2, runsSinceLastFailure: 0, key: "T(b)");

        BaselineStats stats = BaselineStatistics.Combine([a, b]);

        Assert.Equal(2, stats.Cases);
        Assert.Equal(380, stats.Lifetime.Runs);
        Assert.Equal(580, stats.Lifetime.Trials);
        Assert.Equal(5, stats.Lifetime.FirstAttemptFailures);
        Assert.Equal(5.0 / 580, stats.Lifetime.FirstAttemptFailureRate!.Rate);
        Assert.Equal(100, stats.Recent.Runs);
        Assert.Equal(150, stats.Recent.Trials);
        Assert.Equal(1, stats.Recent.FinalFailures);
        Assert.Equal(1, stats.TrailingFinalFailures);
    }

    [Fact]
    public void TheStreakIsTheSmallestAcrossCases()
    {
        TestBaseline a = Baseline(Passes(100), runs: 400, flakyRuns: 1, runsSinceLastFailure: 300,
            lastFailure: FirstSeen.AddDays(1), key: "T(a)");
        TestBaseline b = Baseline(Passes(100), runs: 400, flakyRuns: 1, runsSinceLastFailure: 120,
            lastFailure: FirstSeen.AddDays(9), key: "T(b)");

        BaselineStats stats = BaselineStatistics.Combine([a, b]);

        Assert.Equal(120, stats.RunsSinceLastFailure);
        Assert.Equal(FirstSeen.AddDays(9), stats.LastFailure);
    }

    [Fact]
    public void DurationsComeFromTheSlowestCase()
    {
        TestBaseline fast = Baseline(Passes(100, 10), runs: 400, key: "T(fast)");
        TestBaseline slow = Baseline([.. Passes(60, 200), Flaky()], runs: 90, flakyRuns: 1, runsSinceLastFailure: 0, key: "T(slow)");

        DurationStats durations = BaselineStatistics.Combine([fast, slow]).Durations!;

        Assert.Equal("T(slow)", durations.CaseKey);
        Assert.Equal(60, durations.Samples);
        Assert.Equal(61, durations.WindowRuns);
        Assert.Equal(90, durations.Runs);
        Assert.Equal(200, durations.P99Ms);
    }

    [Fact]
    public void ACaseBelowTheFloorIsNeverTheSlowest()
    {
        TestBaseline thin = Baseline(Passes(4, 10_000), key: "T(thin)");
        TestBaseline full = Baseline(Passes(5, 10), key: "T(full)");

        Assert.Equal("T(full)", BaselineStatistics.Combine([thin, full]).Durations!.CaseKey);
    }

    [Fact]
    public void ASlowestCaseTieGoesToTheFirstKey()
    {
        TestBaseline b = Baseline(Passes(10, 50), key: "T(b)");
        TestBaseline a = Baseline(Passes(10, 50), key: "T(a)");

        Assert.Equal("T(a)", BaselineStatistics.Combine([b, a]).Durations!.CaseKey);
    }

    [Fact]
    public void CombiningMixedEnvironmentsOrTargetsThrows()
    {
        TestBaseline linux = Baseline(Passes(5), key: "T(a)");
        TestBaseline windows = Baseline(Passes(5), key: "T(b)", environment: "os:windows");
        TestBaseline net9 = Baseline(Passes(5), key: "T(b)", target: "net9.0");

        Assert.Throws<ArgumentException>(() => BaselineStatistics.Combine([linux, windows]));
        Assert.Throws<ArgumentException>(() => BaselineStatistics.Combine([linux, net9]));
    }

    [Fact]
    public void CombiningNothingThrows()
    {
        Assert.Throws<ArgumentException>(() => BaselineStatistics.Combine([]));
        Assert.Throws<ArgumentNullException>(() => BaselineStatistics.Combine(null!));
    }

    [Fact]
    public void CombiningADuplicateKeyThrows()
    {
        TestBaseline a = Baseline(Passes(5), key: "T(a)");
        TestBaseline again = Baseline(Passes(9), key: "T(a)");

        Assert.Throws<ArgumentException>(() => BaselineStatistics.Combine([a, again]));
    }

    [Fact]
    public void InputOrderDoesNotMatter()
    {
        TestBaseline a = Baseline([.. Passes(30, 12), Flaky()], runs: 300, flakyRuns: 4, runsSinceLastFailure: 0, key: "T(a)");
        TestBaseline b = Baseline([.. Passes(20, 40), Fail(), Fail()], runs: 250, finalFailures: 6, runsSinceLastFailure: 0, key: "T(b)");
        TestBaseline c = Baseline(Passes(40, 40), runs: 410, key: "T(c)");

        BaselineStats expected = BaselineStatistics.Combine([a, b, c]);

        Assert.Equal(expected, BaselineStatistics.Combine([c, a, b]));
        Assert.Equal(expected, BaselineStatistics.Combine([b, c, a]));
    }

    [Fact]
    public void GroupSplitsByEnvironmentAndTargetInOrder()
    {
        TestBaseline[] baselines =
        [
            Baseline(Passes(5), key: "T(b)", environment: "z", target: "net9.0"),
            Baseline(Passes(5), key: "T(a)", environment: "z", target: "net9.0"),
            Baseline(Passes(5), key: "T(a)", environment: "z", target: null),
            Baseline(Passes(5), key: "T(a)", environment: "a", target: "net8.0"),
            Baseline(Passes(5), key: "T(a)", environment: "z", target: "net8.0"),
        ];

        IReadOnlyList<BaselineGroup> groups = BaselineStatistics.Group(baselines);

        Assert.Equal(
            [("a", "net8.0"), ("z", null), ("z", "net8.0"), ("z", "net9.0")],
            groups.Select(g => (g.EnvironmentKey, g.Target)));
        Assert.Equal(["T(a)", "T(b)"], groups[3].Cases.Select(c => c.TestKey));
    }
}
