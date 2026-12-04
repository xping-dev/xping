// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics;
using Xping.Core.Statistics.Baselines;
using static Xping.Core.Tests.Statistics.Baselines.BaselineFixtures;

namespace Xping.Core.Tests.Statistics.Baselines;

/// <summary>The shared history evidence kinds (Spec 025 §8).</summary>
public sealed class BaselineEvidenceTests
{
    private const string Main = "main";

    public static TheoryData<string> Shapes => [.. HostileBaselineTests.ShapeNames];

    [Fact]
    public void Problem1DurationBaselineText()
    {
        // R-7 over 100 samples: p99 = x[98] + 0.01 × (x[99] − x[98]) = 236.46.
        BaselineStats stats = BaselineStatistics.Of(Baseline([.. Passes(98, 100), Pass(236.4), Pass(242.4)], runs: 412));

        Evidence evidence = BaselineEvidence.DurationBaseline(stats, DurationQuantile.P99, Main)!;

        Assert.Equal("durationBaseline", evidence.Kind);
        Assert.Equal(EvidenceSource.History, evidence.Source);
        Assert.Equal("p99 236 ms over the last 100 of 412 runs on `main`.", evidence.Text);
        Assert.Equal(236.46, evidence.Data["p99Ms"].NumberValue);
        Assert.Equal("p99", evidence.Data["quantile"].TextValue);
        Assert.Equal(100, evidence.Data["samples"].WholeNumberValue);
        Assert.Equal(100, evidence.Data["window"].WholeNumberValue);
        Assert.Equal(412, evidence.Data["runs"].WholeNumberValue);
    }

    [Fact]
    public void Problem2FailureHistoryText()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(100), runs: 380));

        Evidence evidence = BaselineEvidence.FailureHistory(stats, Main)!;

        Assert.Equal("failureHistory", evidence.Kind);
        Assert.Equal("0 failures in 380 runs on `main`.", evidence.Text);
        Assert.Equal(0.0, evidence.Data["rate"].NumberValue);
        Assert.Equal(380, evidence.Data["runsSinceLastFailure"].WholeNumberValue);
        Assert.False(evidence.Data.ContainsKey("lastFailure"));
    }

    [Fact]
    public void Problem3FailureHistoryText()
    {
        DateTimeOffset lastFailure = new(2026, 11, 28, 18, 40, 12, 345, TimeSpan.FromHours(1));
        BaselineStats flaky = BaselineStatistics.Of(Baseline(
            Passes(100), runs: 376, flakyRuns: 20, finalFailures: 3, runsSinceLastFailure: 2, lastFailure: lastFailure));
        BaselineStats stable = BaselineStatistics.Of(Baseline(Passes(100), runs: 377));

        Evidence flakyEvidence = BaselineEvidence.FailureHistory(flaky, Main)!;

        Assert.Equal("23 of 376 runs on `main` failed first time (6.1 %); 20 passed on retry.", flakyEvidence.Text);
        Assert.Equal(23.0 / 376, flakyEvidence.Data["rate"].NumberValue);
        Assert.Equal("2026-11-28T17:40:12.345Z", flakyEvidence.Data["lastFailure"].TextValue);
        Assert.Equal("0 failures in 377 runs on `main`.", BaselineEvidence.FailureHistory(stable, Main)!.Text);
    }

    [Fact]
    public void ALongEnoughStreakIsStated()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(
            Passes(100), runs: 380, flakyRuns: 20, finalFailures: 3, runsSinceLastFailure: 300));

        Assert.Equal(
            "23 of 380 runs on `main` failed first time (6.1 %); 20 passed on retry; none in the last 300.",
            BaselineEvidence.FailureHistory(stats, Main)!.Text);
    }

    [Fact]
    public void RecentFailuresTextOverTheDefaultWindow()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(
            [Fail(), .. Enumerable.Repeat(Flaky(), 5), .. Passes(94)], runs: 400, flakyRuns: 5, finalFailures: 1));

        Evidence evidence = BaselineEvidence.RecentFailures(stats, Main)!;

        Assert.Equal("recentFailures", evidence.Kind);
        Assert.Equal("6 of the last 100 runs on `main` failed first time (6 %); 5 passed on retry.", evidence.Text);
        Assert.Equal(100, evidence.Data["runs"].WholeNumberValue);
        Assert.Equal(0, evidence.Data["trailingFinalFailures"].WholeNumberValue);
    }

    [Fact]
    public void RecentFailuresSayTheLastRunsFailed()
    {
        BaselineStats broken = BaselineStatistics.Of(Baseline([.. Passes(97), Fail(), Fail(), Fail()], finalFailures: 3));
        BaselineStats clean = BaselineStatistics.Of(Baseline(Passes(100), runs: 400));
        BaselineStats oneFailure = BaselineStatistics.Of(Baseline([.. Passes(99), Fail()], finalFailures: 1));

        Assert.Equal(
            "3 of the last 100 runs on `main` failed first time (3 %); 0 passed on retry; the last 3 failed.",
            BaselineEvidence.RecentFailures(broken, Main)!.Text);
        Assert.Equal("0 failures in the last 100 runs on `main`.", BaselineEvidence.RecentFailures(clean, Main)!.Text);
        Assert.DoesNotContain("the last 1 failed", BaselineEvidence.RecentFailures(oneFailure, Main)!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void DurationTextSaysHowManySamplesPassed()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline([.. Passes(97, 100), Fail(), Flaky(), Fail()], runs: 412, finalFailures: 2, flakyRuns: 1));

        Assert.Equal(
            "p50 100 ms over 97 passing of the last 100 of 412 runs on `main`.",
            BaselineEvidence.DurationBaseline(stats, DurationQuantile.P50, Main)!.Text);
    }

    [Fact]
    public void EveryBuilderReturnsNullBelowTheFloor()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(4)));

        Assert.Null(BaselineEvidence.FailureHistory(stats, Main));
        Assert.Null(BaselineEvidence.RecentFailures(stats, Main));
        foreach (DurationQuantile quantile in Enum.GetValues<DurationQuantile>())
            Assert.Null(BaselineEvidence.DurationBaseline(stats, quantile, Main));
    }

    [Fact]
    public void AShortWindowGivesNoRecentFailuresButLifetimeStillCounts()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(4), runs: 380));

        Assert.NotNull(BaselineEvidence.FailureHistory(stats, Main));
        Assert.Null(BaselineEvidence.RecentFailures(stats, Main));
        Assert.Null(BaselineEvidence.DurationBaseline(stats, DurationQuantile.P99, Main));
    }

    [Fact]
    public void DataKeysAreTheDocumentedOnes()
    {
        BaselineStats one = BaselineStatistics.Of(Baseline(
            [Flaky(), .. Passes(99)], runs: 380, flakyRuns: 3, runsSinceLastFailure: 99, lastFailure: FirstSeen));
        BaselineStats cases = BaselineStatistics.Combine(
        [
            Baseline([Flaky(), .. Passes(99)], runs: 380, flakyRuns: 3, lastFailure: FirstSeen, key: "T(1)"),
            Baseline(Passes(100), runs: 380, key: "T(2)"),
        ]);

        Assert.Equal(
            ["finalFailures", "firstAttemptFailures", "flakyRuns", "lastFailure", "rate", "rateHigh", "rateLow", "runs", "runsSinceLastFailure"],
            Keys(BaselineEvidence.FailureHistory(one, Main)));
        Assert.Equal(
            ["caseRuns", "cases", "finalFailures", "firstAttemptFailures", "flakyRuns", "lastFailure", "rate", "runs", "runsSinceLastFailure"],
            Keys(BaselineEvidence.FailureHistory(cases, Main)));
        Assert.Equal(
            ["finalFailures", "firstAttemptFailures", "flakyRuns", "rate", "rateHigh", "rateLow", "runs", "trailingFinalFailures"],
            Keys(BaselineEvidence.RecentFailures(one, Main)));
        Assert.Equal(
            ["caseRuns", "cases", "finalFailures", "firstAttemptFailures", "flakyRuns", "rate", "runs", "trailingFinalFailures"],
            Keys(BaselineEvidence.RecentFailures(cases, Main)));
        Assert.Equal(
            ["dispersion", "p50Ms", "p95Ms", "p99Ms", "quantile", "runs", "samples", "window"],
            Keys(BaselineEvidence.DurationBaseline(one, DurationQuantile.P95, Main)));
        Assert.Equal(
            ["cases", "dispersion", "p50Ms", "p95Ms", "p99Ms", "quantile", "runs", "samples", "window"],
            Keys(BaselineEvidence.DurationBaseline(cases, DurationQuantile.P95, Main)));
    }

    [Theory]
    [InlineData(4.2, "4.2 ms")]
    [InlineData(5, "5 ms")]
    [InlineData(4.96, "5 ms")]
    [InlineData(4.25, "4.3 ms")]
    [InlineData(4.15, "4.2 ms")]
    [InlineData(9.94, "9.9 ms")]
    [InlineData(0.04, "0 ms")]
    [InlineData(236.46, "236 ms")]
    [InlineData(10.45, "10 ms")]
    [InlineData(12.5, "13 ms")]
    [InlineData(12345.5, "12346 ms")]
    public void NumbersAreRoundedAsDocumented(double ms, string expected)
    {
        Assert.Equal(expected, BaselineText.Milliseconds(ms));
    }

    [Theory]
    [InlineData(236.455, 236.46)]
    [InlineData(0.005, 0.01)]
    [InlineData(1.005, 1.01)]
    [InlineData(141.2, 141.2)]
    [InlineData(1e300, 1e300)]
    public void DataDurationsAreRoundedToHundredths(double ms, double expected)
    {
        Assert.Equal(expected, BaselineText.DataMilliseconds(ms));
    }

    [Fact]
    public void DataDispersionIsRoundedToHundredths()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(PassesOf(10, 11, 12, 13, 14, 15, 30)));
        Evidence evidence = BaselineEvidence.DurationBaseline(stats, DurationQuantile.P50, Main)!;

        double dispersion = evidence.Data["dispersion"].NumberValue;

        Assert.Equal(Math.Round(stats.Durations!.Dispersion, 2, MidpointRounding.AwayFromZero), dispersion, 10);
        Assert.Equal(dispersion, Math.Round(dispersion, 2));
    }

    [Theory]
    [InlineData(0.0, "0 %")]
    [InlineData(1.0, "100 %")]
    [InlineData(0.06, "6 %")]
    [InlineData(0.0611, "6.1 %")]
    [InlineData(0.00125, "0.1 %")]
    [InlineData(0.0005, "0.1 %")]
    [InlineData(0.000_499, "<0.1 %")]
    [InlineData(1e-300, "<0.1 %")]
    [InlineData(0.9994, "99.9 %")]
    [InlineData(0.9995, ">99.9 %")]
    [InlineData(1 - 1e-12, ">99.9 %")]
    public void RatesNeverReadZeroOrHundredWhenTheyArent(double rate, string expected)
    {
        Assert.Equal(expected, RateText.Percent(rate));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void ARateOutsideZeroToOneIsRefused(double rate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RateText.Percent(rate));
    }

    [Fact]
    public void AWindowLongerThanRunsRaisesRunsInText()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(100), runs: 3));

        Assert.Equal("0 failures in 100 runs on `main`.", BaselineEvidence.FailureHistory(stats, Main)!.Text);
        Assert.Equal(
            "p99 10 ms over the last 100 runs on `main`.",
            BaselineEvidence.DurationBaseline(stats, DurationQuantile.P99, Main)!.Text);
    }

    [Fact]
    public void ALongBranchNameIsCut()
    {
        string branch = new('b', 300);
        BaselineStats stats = BaselineStatistics.Of(Baseline(
            Passes(100), runs: 380, flakyRuns: 20, finalFailures: 3, runsSinceLastFailure: 300));

        foreach (Evidence evidence in new[]
                 {
                     BaselineEvidence.FailureHistory(stats, branch)!,
                     BaselineEvidence.RecentFailures(stats, branch)!,
                     BaselineEvidence.DurationBaseline(stats, DurationQuantile.P99, branch)!,
                 })
        {
            Assert.InRange(evidence.Text.Length, 1, FindingText.MaxSentenceLength);
            Assert.Contains(FindingText.Name(branch), evidence.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(branch, evidence.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CombinedCasesCountCaseRunsInText()
    {
        TestBaseline[] cases =
        [
            Baseline(Passes(100), runs: 380, flakyRuns: 20, finalFailures: 3, runsSinceLastFailure: 300, key: "T(1)"),
            .. Enumerable.Range(2, 4).Select(i => Baseline(Passes(100), runs: 380, key: $"T({i})")),
        ];
        TestBaseline[] stableCases = [.. Enumerable.Range(1, 5).Select(i => Baseline(Passes(100), runs: 380, key: $"T({i})"))];

        Evidence flaky = BaselineEvidence.FailureHistory(BaselineStatistics.Combine(cases), Main)!;
        Evidence stable = BaselineEvidence.FailureHistory(BaselineStatistics.Combine(stableCases), Main)!;

        // No streak clause for cases.
        Assert.Equal("23 of 1900 runs of 5 variants on `main` failed first time (1.2 %); 20 passed on retry.", flaky.Text);
        Assert.Equal(380, flaky.Data["runs"].WholeNumberValue);
        Assert.Equal(1900, flaky.Data["caseRuns"].WholeNumberValue);
        Assert.Equal(5, flaky.Data["cases"].WholeNumberValue);
        Assert.Equal(23.0 / 1900, flaky.Data["rate"].NumberValue);
        Assert.Equal("0 failures in 1900 runs of 5 variants on `main`.", stable.Text);
        Assert.Equal(
            "0 failures in the last 500 runs of 5 variants on `main`.",
            BaselineEvidence.RecentFailures(BaselineStatistics.Combine(stableCases), Main)!.Text);
    }

    [Fact]
    public void CombinedDurationsCiteTheSlowestCasesWindow()
    {
        BaselineStats stats = BaselineStatistics.Combine(
        [
            Baseline(Passes(100, 10), runs: 412, key: "T(1)"),
            Baseline(Passes(50, 300), runs: 60, key: "T(2)"),
        ]);

        Evidence evidence = BaselineEvidence.DurationBaseline(stats, DurationQuantile.P99, Main)!;

        Assert.Equal("p99 300 ms over the last 50 of 60 runs on `main`, slowest of 2 variants.", evidence.Text);
        Assert.Equal(50, evidence.Data["window"].WholeNumberValue);
        Assert.Equal(60, evidence.Data["runs"].WholeNumberValue);
        Assert.Equal(2, evidence.Data["cases"].WholeNumberValue);
    }

    [Fact]
    public void ATinyNonZeroRateIsNotZeroInData()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(100), runs: int.MaxValue, flakyRuns: 1));

        Evidence evidence = BaselineEvidence.FailureHistory(stats, Main)!;

        Assert.True(evidence.Data["rate"].NumberValue > 0);
        Assert.Contains("(<0.1 %)", evidence.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void JustUnderTenMillisecondsReadsTen()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(5, 9.97)));

        Evidence evidence = BaselineEvidence.DurationBaseline(stats, DurationQuantile.P50, Main)!;

        Assert.Equal("p50 10 ms over the last 5 runs on `main`.", evidence.Text);
        Assert.Equal(9.97, evidence.Data["p50Ms"].NumberValue);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AnyBaselineGivesEvidenceThatConstructs(string shape)
    {
        BaselineStats stats = BaselineStatistics.Of(HostileBaselineTests.Shape(shape, "T(a)"));

        Evidence? lifetime = BaselineEvidence.FailureHistory(stats, Main);
        Evidence? recent = BaselineEvidence.RecentFailures(stats, Main);

        foreach (Evidence? evidence in new[] { lifetime, recent })
        {
            if (evidence is null)
                continue;
            Assert.InRange(evidence.Data["rate"].NumberValue, 0, 1);
            Assert.True(evidence.Data["firstAttemptFailures"].WholeNumberValue <= evidence.Data["runs"].WholeNumberValue);
            Assert.InRange(evidence.Text.Length, 1, FindingText.MaxSentenceLength);
        }

        foreach (DurationQuantile quantile in Enum.GetValues<DurationQuantile>())
        {
            Evidence? durations = BaselineEvidence.DurationBaseline(stats, quantile, Main);
            Assert.Equal(stats.Durations is null, durations is null);
            if (durations is not null)
                Assert.InRange(durations.Text.Length, 1, FindingText.MaxSentenceLength);
        }
    }

    [Fact]
    public void NullArgumentsThrow()
    {
        BaselineStats stats = BaselineStatistics.Of(Baseline(Passes(10)));

        Assert.Throws<ArgumentNullException>(() => BaselineEvidence.FailureHistory(null!, Main));
        Assert.Throws<ArgumentNullException>(() => BaselineEvidence.RecentFailures(stats, null!));
        Assert.Throws<ArgumentNullException>(() => BaselineEvidence.DurationBaseline(stats, DurationQuantile.P99, null!));
    }

    private static string[] Keys(Evidence? evidence) => [.. evidence!.Data.Keys];
}
