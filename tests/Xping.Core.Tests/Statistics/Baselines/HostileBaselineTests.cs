// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics.Baselines;
using Xping.Core.Tests.Rules;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Statistics.Baselines.BaselineFixtures;

namespace Xping.Core.Tests.Statistics.Baselines;

/// <summary>History is untrusted (Spec 025 §9): any baseline gives finite, self-consistent numbers.</summary>
public sealed class HostileBaselineTests
{
    public static TheoryData<string> Shapes => [.. ShapeNames];

    internal static readonly string[] ShapeNames =
    [
        "Extreme", "Random(1)", "Random(2)", "Random(3)",
        "NegativeCounters", "FailuresAboveRuns", "LifetimeBelowWindow", "StreakTooLong",
        "WindowLongerThanRuns", "NonFiniteDurations", "DispersionOverflow", "MaxCounters", "NullWindow",
    ];

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AnyBaselineGivesFiniteStats(string shape)
    {
        TestBaseline baseline = Shape(shape, "T(a)");

        BaselineStats stats = BaselineStatistics.Of(baseline);

        AssertSane(stats, cases: 1);
        Assert.True(stats.Recent.FlakyRuns <= stats.Lifetime.FlakyRuns);
        Assert.True(stats.Recent.FinalFailures <= stats.Lifetime.FinalFailures);
        Assert.True(stats.Recent.Runs <= stats.Lifetime.Runs);
        Assert.InRange(stats.RunsSinceLastFailure, 0, stats.Lifetime.Runs - stats.Lifetime.FirstAttemptFailures);
        if (stats.Lifetime.FirstAttemptFailures == 0)
            Assert.Null(stats.LastFailure);

        IReadOnlyList<BaselineSample> window = baseline.Window ?? [];
        int newest = -1;
        for (int i = 0; i < window.Count; i++)
        {
            if (window[i].Outcome is RunOutcome.Fail or RunOutcome.Flaky)
                newest = i;
        }

        if (newest >= 0)
            Assert.True(stats.RunsSinceLastFailure <= window.Count - 1 - newest);

        SignatureMatches matches = BaselineStatistics.MatchSignature(baseline, SignatureA);
        Assert.InRange(matches.Matches, 0, matches.FailuresWithSignature);
        Assert.InRange(matches.FailuresWithSignature, 0, matches.Failures);
    }

    [Fact]
    public void EveryShapeCombinedGivesFiniteStats()
    {
        TestBaseline[] cases = [.. ShapeNames.Select(name => Shape(name, $"T({name})"))];

        AssertSane(BaselineStatistics.Combine(cases), cases.Length);
    }

    [Fact]
    public void AWindowLongerThanRunsRaisesRuns()
    {
        BaselineStats stats = BaselineStatistics.Of(Shape("WindowLongerThanRuns", "T"));

        Assert.Equal(100, stats.Lifetime.Runs);
        Assert.Equal(100, stats.Recent.Runs);
    }

    [Fact]
    public void LifetimeCountersAreRaisedToTheWindows()
    {
        BaselineStats stats = BaselineStatistics.Of(Shape("LifetimeBelowWindow", "T"));

        Assert.Equal(2, stats.Lifetime.FlakyRuns);
        Assert.Equal(3, stats.Lifetime.FinalFailures);
        Assert.Equal(380, stats.Lifetime.Runs);
    }

    [Fact]
    public void ADispersionOverflowIsZero()
    {
        DurationStats durations = BaselineStatistics.Of(Shape("DispersionOverflow", "T")).Durations!;

        Assert.Equal(0, durations.Dispersion);
        Assert.Equal(double.MaxValue, durations.P99Ms);
    }

    [Fact]
    public void SameInputSameBits()
    {
        TestBaseline[] cases =
        [
            .. Enumerable.Range(0, 8).Select(i =>
                AdversarialBaselines.Random((ulong)(i % 3) + 1, $"T({i})", Env, null, SignatureA)),
        ];
        string expected = Bits(BaselineStatistics.Combine(cases));

        for (ulong seed = 1; seed <= 20; seed++)
        {
            SplitMix64 random = new(seed);
            TestBaseline[] shuffled = [.. cases.OrderBy(_ => random.Next())];

            Assert.Equal(expected, Bits(BaselineStatistics.Combine(shuffled)));
            Assert.Equal(expected, Bits(BaselineStatistics.Combine(shuffled)));
        }

        foreach (TestBaseline baseline in cases)
            Assert.Equal(Bits(BaselineStatistics.Of(baseline)), Bits(BaselineStatistics.Of(baseline)));
    }

    // Round-trip JSON writes every double's shortest exact form, so equal text is equal bits.
    private static string Bits(BaselineStats stats) => JsonSerializer.Serialize(stats);

    private static void AssertSane(BaselineStats stats, int cases)
    {
        Assert.Equal(cases, stats.Cases);
        foreach (FailureStats part in new[] { stats.Lifetime, stats.Recent })
        {
            Assert.True(part.Runs >= 0);
            Assert.True(part.Trials >= part.Runs);
            Assert.Equal(part.FlakyRuns + part.FinalFailures, part.FirstAttemptFailures);
            Assert.True(part.FirstAttemptFailures <= part.Trials);
            foreach (RateEstimate? rate in new[] { part.FirstAttemptFailureRate, part.FinalFailureRate, part.RecoveryRate })
            {
                if (rate is null)
                    continue;
                Assert.InRange(rate.Rate, 0, 1);
                Assert.InRange(rate.Low, 0, rate.Rate);
                Assert.InRange(rate.High, rate.Rate, 1);
            }

            Assert.Equal(HistoryConfidences.ForRuns(part.Runs), part.Confidence);
        }

        Assert.True(stats.RunsSinceLastFailure >= 0);
        Assert.True(stats.TrailingFinalFailures >= 0);
        if (stats.Durations is { } d)
        {
            Assert.True(d.Samples >= HistoryConfidences.Floor);
            foreach (double value in new[] { d.P50Ms, d.P95Ms, d.P99Ms, d.Dispersion })
            {
                Assert.True(double.IsFinite(value), $"{value} is not finite.");
                Assert.True(value >= 0);
            }

            Assert.True(d.P50Ms <= d.P95Ms && d.P95Ms <= d.P99Ms);
            foreach (DurationQuantile quantile in Enum.GetValues<DurationQuantile>())
                Assert.NotNull(d.Confidence(quantile));
        }
    }

    internal static TestBaseline Shape(string name, string key) => name switch
    {
        "Extreme" => AdversarialBaselines.Extreme(key, Env, null, SignatureA),
        "Random(1)" => AdversarialBaselines.Random(1, key, Env, null, SignatureA),
        "Random(2)" => AdversarialBaselines.Random(2, key, Env, null, SignatureA),
        "Random(3)" => AdversarialBaselines.Random(3, key, Env, null, SignatureA),
        "NegativeCounters" => Baseline([.. Passes(10), Flaky()], runs: -5, flakyRuns: -3, finalFailures: -7,
            runsSinceLastFailure: -9, lastFailure: FirstSeen, key: key),
        "FailuresAboveRuns" => Baseline(Passes(10), runs: 20, flakyRuns: 30, finalFailures: 40, runsSinceLastFailure: 15, key: key),
        "LifetimeBelowWindow" => Baseline([.. Passes(95), Flaky(), Fail(), Flaky(), Fail(), Fail()], runs: 380,
            runsSinceLastFailure: 380, key: key),
        "StreakTooLong" => Baseline([.. Passes(50), Flaky(), .. Passes(20)], runs: 300, flakyRuns: 10, runsSinceLastFailure: 1_000, key: key),
        "WindowLongerThanRuns" => Baseline(Passes(100), runs: 3, key: key),
        "NonFiniteDurations" => Baseline(
            [.. PassesOf(double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1, 4, 5, 6, 7), Pass(null)], key: key),
        "DispersionOverflow" => Baseline(PassesOf(0.001, 0.001, 0.001, double.MaxValue, double.MaxValue), key: key),
        "MaxCounters" => Baseline(Passes(100, double.MaxValue), runs: int.MaxValue, flakyRuns: int.MaxValue,
            finalFailures: int.MaxValue, runsSinceLastFailure: int.MaxValue, lastFailure: FirstSeen.AddYears(-5), key: key),
        "NullWindow" => Baseline([], runs: 50, flakyRuns: 1, runsSinceLastFailure: 10, key: key) with { Window = null! },
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}
