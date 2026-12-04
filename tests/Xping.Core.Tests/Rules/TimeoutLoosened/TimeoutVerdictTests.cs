// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Matching;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;
using Xping.Testing;
using static Xping.Core.Tests.Rules.TimeoutLoosened.Xp002;
using static Xping.Core.Tests.Rules.TimeoutLoosened.Xp002History;

namespace Xping.Core.Tests.Rules.TimeoutLoosened;

/// <summary>Spec 029 §7, §9's history parts, §10, §12.2: the verdict from history.</summary>
public sealed class TimeoutVerdictTests
{
    private const string Problem1Path = "tests/Acme.Orders.Tests/OrderServiceTests.cs";
    private const string Problem1Message =
        "Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 100 of 412 runs; runner 1.7× slower: re-run, don't change the test.";

    private static readonly IReadOnlyList<TestChange> Problem1Changes = Problem1();
    private static readonly string Problem1Key = Key(Problem1Changes.First(c => c.Old?.Test.Timeouts.Count > 0).Old!.Test);

    [Fact]
    public void TheProblem1VerdictIsRerun()
    {
        Finding finding = Assert.Single(Problem1History(p99: 236).Ran(Problem1Key).Others(1.7).Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal(Problem1Message, finding.Message);
        Assert.Equal(["timeoutChange", "durationBaseline", "runnerSpeed", "timeoutVerdict"], Xp001.Kinds(finding));
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.High, 100), finding.HistoryConfidence);

        Evidence baseline = Xp001.Item(finding, "durationBaseline");
        Assert.Equal(EvidenceSource.History, baseline.Source);
        Assert.Equal("p99 236 ms over the last 100 of 412 runs on `main`.", baseline.Text);
        Assert.Equal((181.0, 224.0, 236.0), (baseline.Data["p50Ms"].NumberValue, baseline.Data["p95Ms"].NumberValue, baseline.Data["p99Ms"].NumberValue));

        // The changed test is left out of the factor (Spec 024 §9.2).
        Evidence speed = Xp001.Item(finding, "runnerSpeed");
        Assert.Equal(EvidenceSource.History, speed.Source);
        Assert.Equal("This run's runner was 1.7× slower than usual (median of 120 tests).", speed.Text);
        Assert.Equal(1.7, speed.Data["factor"].NumberValue);
        Assert.Equal(120, Xp001.Whole(speed, "tests"));
        Assert.Equal(Env, Xp001.Text(speed, "environmentKey"));
        Assert.Equal(Net8, Xp001.Text(speed, "target"));

        Evidence verdict = Xp001.Item(finding, "timeoutVerdict");
        Assert.Equal(EvidenceSource.Verdict, verdict.Source);
        Assert.Equal("The old limit cleared p99 on `main`, and this runner was 1.7× slower: re-run, don't change the test.", verdict.Text);
        Assert.Equal("rerun", Xp001.Text(verdict, "verdict"));
        Assert.Equal((250.0, 236.0, 1.7), (verdict.Data["oldMs"].NumberValue, verdict.Data["p99Ms"].NumberValue, verdict.Data["factor"].NumberValue));
        Assert.False(verdict.Data["productionChanged"].BooleanValue);
    }

    [Fact]
    public void ProductionChangesGiveSuiteSlowdown()
    {
        Finding finding = Assert.Single(Problem1History(p99: 236).Ran(Problem1Key).Others(1.7)
            .Run(Problem1Changes, [Changed(Problem1Path), Changed("src/Acme.Orders/OrderService.cs", FileRole.Production)]));

        Assert.Equal(
            "Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 100 of 412 runs; suite-wide slowdown (1.7×): slow runner or shared code changed.",
            finding.Message);
        Evidence verdict = Xp001.Item(finding, "timeoutVerdict");
        Assert.Equal("suiteSlowdown", Xp001.Text(verdict, "verdict"));
        Assert.True(verdict.Data["productionChanged"].BooleanValue);
        Assert.Equal(
            "The old limit cleared p99 on `main`, but the suite ran 1.7× slower and production code changed: slow runner or shared code changed.",
            verdict.Text);
    }

    [Fact]
    public void WithoutARunTheVerdictIsLimitHeld()
    {
        Finding finding = Assert.Single(Problem1History(p99: 236).Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 100 of 412 runs, within the old limit.", finding.Message);
        Assert.Equal(["timeoutChange", "durationBaseline", "timeoutVerdict"], Xp001.Kinds(finding));
        Evidence verdict = Xp001.Item(finding, "timeoutVerdict");
        Assert.Equal("limitHeld", Xp001.Text(verdict, "verdict"));
        Assert.False(verdict.Data.ContainsKey("factor"));
        Assert.Equal("p99 236 ms on `main` is within the old 250 ms limit.", verdict.Text);
    }

    [Fact]
    public void APartialLimitBelowP99HasNoVerdict()
    {
        Finding finding = Assert.Single(Problem1History(p99: 300).Ran(Problem1Key).Others(1.7).Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms); p99 300 ms over the last 100 of 412 runs.", finding.Message);
        Assert.Equal(["timeoutChange", "durationBaseline", "runnerSpeed"], Xp001.Kinds(finding));
    }

    [Fact]
    public void AWholeTestLimitBelowP99IsLimitTight()
    {
        TestFacts old = Test(T(8, 250, Attr));
        TestFacts @new = Test(T(8, 2000, Attr));
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Key(old), Problem1Window(300), runs: 412)
            .Ran(Key(@new)).Others(1.7)
            .Run(Xp001.Modified(old, @new), [Changed(Xp001.Path)]));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms); p99 300 ms over the last 100 of 412 runs, above the old limit.", finding.Message);
        Evidence verdict = Xp001.Item(finding, "timeoutVerdict");
        Assert.Equal("limitTight", Xp001.Text(verdict, "verdict"));
        Assert.False(verdict.Data.ContainsKey("factor"));
        Assert.Equal("p99 300 ms on `main` is above the old 250 ms limit: it was already tight.", verdict.Text);
    }

    [Fact]
    public void LowConfidenceIsWorded()
    {
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Problem1Key, Passes(20, 236), runs: 412)
            .Ran(Problem1Key).Others(1.7)
            .Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal(
            "Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 20 of 412 runs; runner 1.7× slower: re-run, don't change the test (low confidence).",
            finding.Message);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Low, 20), finding.HistoryConfidence);
    }

    [Fact]
    public void BelowTheFloorTheMessageIsDiffOnly()
    {
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Problem1Key, Passes(4, 236), runs: 412)
            .Ran(Problem1Key).Others(1.7)
            .Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms).", finding.Message);
        Assert.Equal(["timeoutChange"], Xp001.Kinds(finding));
        Assert.Null(finding.HistoryConfidence);
    }

    [Fact]
    public void TheCitedCandidateExplainsTheVerdict()
    {
        // The other environment's runner is slower, but 100 ms × 2 stays under 250 ms.
        Finding finding = Assert.Single(Problem1History(p99: 236)
            .Baseline(Problem1Key, Passes(100, 100), environment: Other)
            .Ran(Problem1Key).Others(1.7)
            .Ran(Problem1Key, environment: Other).Others(2.0, environment: Other)
            .Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal(Problem1Message, finding.Message);
        Assert.Equal(Env, Xp001.Text(Xp001.Item(finding, "timeoutVerdict"), "environmentKey"));
        Assert.Equal(Env, Xp001.Text(Xp001.Item(finding, "runnerSpeed"), "environmentKey"));
    }

    [Fact]
    public void AnUnresolvedRemovalDoesNotTakeTheVerdict()
    {
        TestFacts old = Test(T(20, 250), Unresolved(22));
        TestFacts @new = Test(T(20, 2000));
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Key(old), Problem1Window(), runs: 412)
            .Ran(Key(@new)).Others(1.7)
            .Run(Xp001.Modified(old, @new), [Changed(Xp001.Path)]));

        Assert.Equal(["raised", "removed"], ChangeKinds(finding));
        Evidence verdict = Xp001.Item(finding, "timeoutVerdict");
        Assert.Equal(("rerun", 250.0), (Xp001.Text(verdict, "verdict"), verdict.Data["oldMs"].NumberValue));
    }

    [Fact]
    public void AnUnresolvedRemovalCitesTheBaselineWithoutAVerdict()
    {
        TestFacts old = Test(Unresolved(22));
        TestFacts @new = Test();
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Key(old), Problem1Window(), runs: 412)
            .Run(Xp001.Modified(old, @new), [Changed(Xp001.Path)]));

        Assert.Equal("Timeout `WaitAsync(Settings.ImportTimeout)` removed; p99 236 ms over the last 100 of 412 runs.", finding.Message);
        Assert.Equal(["timeoutChange", "durationBaseline"], Xp001.Kinds(finding));
        Assert.Equal(DetectionConfidence.Medium, finding.Confidence);
    }

    [Fact]
    public void ASlowRunnerThatCantExplainATimeoutIsLimitHeld()
    {
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Problem1Key, Passes(100, 50), runs: 412)
            .Ran(Problem1Key).Others(1.7)
            .Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.EndsWith(", within the old limit.", finding.Message, StringComparison.Ordinal);
        Assert.Equal(["timeoutChange", "durationBaseline", "runnerSpeed", "timeoutVerdict"], Xp001.Kinds(finding));
        Evidence verdict = Xp001.Item(finding, "timeoutVerdict");
        Assert.Equal("limitHeld", Xp001.Text(verdict, "verdict"));
        Assert.False(verdict.Data.ContainsKey("factor"));
    }

    [Fact]
    public void AFactorUnderTheThresholdIsNotASlowRunner()
    {
        // 236 ms × 1.1 is past 250 ms, but 1.1 is no slow runner.
        Finding finding = Assert.Single(Problem1History(p99: 236).Ran(Problem1Key).Others(1.1).Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal("limitHeld", Xp001.Text(Xp001.Item(finding, "timeoutVerdict"), "verdict"));
        Assert.Equal("This run's runner was 1.1× slower than usual (median of 120 tests).", Xp001.Item(finding, "runnerSpeed").Text);
    }

    [Fact]
    public void AFasterRunnerReadsAsSlow()
    {
        Finding finding = Assert.Single(Problem1History(p99: 236).Ran(Problem1Key).Others(0.9).Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal("This run's runner was 0.9× as slow as usual (median of 120 tests).", Xp001.Item(finding, "runnerSpeed").Text);
    }

    [Fact]
    public void CandidatesInTheRunWin()
    {
        // The other environment's p99 is higher, but the PR didn't run there.
        Finding finding = Assert.Single(Problem1History(p99: 236)
            .Baseline(Problem1Key, Problem1Window(300), runs: 412, environment: Other)
            .Ran(Problem1Key).Others(1.0)
            .Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal(Env, Xp001.Text(Xp001.Item(finding, "timeoutVerdict"), "environmentKey"));
        Assert.Equal(236.0, Xp001.Item(finding, "durationBaseline").Data["p99Ms"].NumberValue);
    }

    [Fact]
    public void ThinHistoryInTheRunGivesNoVerdict()
    {
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Problem1Key, Problem1Window(), runs: 412, environment: Other)
            .Baseline(Problem1Key, Passes(4, 236))
            .Ran(Problem1Key).Others(1.7)
            .Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms).", finding.Message);
        Assert.Equal(["timeoutChange"], Xp001.Kinds(finding));
    }

    [Fact]
    public void WithoutARunTheHighestP99IsCited()
    {
        Finding finding = Assert.Single(Problem1History(p99: 236)
            .Baseline(Problem1Key, Problem1Window(240), runs: 412, environment: Other)
            .Run(Problem1Changes, [Changed(Problem1Path)]));

        Evidence verdict = Xp001.Item(finding, "timeoutVerdict");
        Assert.Equal(("limitHeld", Other), (Xp001.Text(verdict, "verdict"), Xp001.Text(verdict, "environmentKey")));
        Assert.Equal(240.0, verdict.Data["p99Ms"].NumberValue);
    }

    [Fact]
    public void AnUnknownDiffGivesNoFactor()
    {
        Finding finding = Assert.Single(Problem1History(p99: 236).Ran(Problem1Key).Others(1.7).Run(Problem1Changes, changedFiles: null));

        Assert.Equal(["timeoutChange", "durationBaseline", "timeoutVerdict"], Xp001.Kinds(finding));
        Assert.Equal("limitHeld", Xp001.Text(Xp001.Item(finding, "timeoutVerdict"), "verdict"));
    }

    [Fact]
    public void ARenamedTestFindsItsOldHistory()
    {
        TestFacts old = Test("Import", 10, T(20, 250));
        TestFacts @new = Test("ImportAll", 10, T(20, 2000));
        FileFacts file = RuleSamples.File(Xp001.Path, old: [old], @new: [@new]);
        IReadOnlyList<TestChange> changes = [RuleSamples.Paired(TestChangeKind.Renamed, file, old, @new)];

        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Key(old), Problem1Window(), runs: 412)
            .Ran(Key(@new)).Others(1.7)
            .Run(changes, [Changed(Xp001.Path)]));

        Assert.Equal(Problem1Message, finding.Message);
    }

    [Fact]
    public void CasesCombineToTheSlowestCase()
    {
        TestFacts old = Test(T(20, 250));
        TestFacts @new = Test(T(20, 2000));
        Finding finding = Assert.Single(new Xp002History()
            .Baseline(Key(old) + "#c1", Passes(100, 100), runs: 412)
            .Baseline(Key(old) + "#c2", Problem1Window(), runs: 412)
            .Run(Xp001.Modified(old, @new), [Changed(Xp001.Path)]));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms); p99 236 ms over the last 100 of 412 runs, within the old limit.", finding.Message);
        Assert.Equal("p99 236 ms over the last 100 of 412 runs on `main`, slowest of 2 variants.", Xp001.Item(finding, "durationBaseline").Text);
    }

    [Fact]
    public void HistoryConfidenceIsTheWeakestCited()
    {
        Finding finding = Assert.Single(Problem1History(p99: 236).Ran(Problem1Key).Others(1.7, count: 40).Run(Problem1Changes, [Changed(Problem1Path)]));

        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Medium, 40), finding.HistoryConfidence);
    }

    [Fact]
    public void TheP99SharesTheMessageUnit()
    {
        TestFacts old = Test(T(20, 10_000));
        TestFacts @new = Test(T(20, 30_000));

        Finding shortP99 = Assert.Single(new Xp002History().Baseline(Key(old), Passes(100, 40)).Run(Xp001.Modified(old, @new), [Changed(Xp001.Path)]));
        Assert.Equal("Timeout raised 3× (10000 ms → 30000 ms); p99 40 ms over the last 100 runs, within the old limit.", shortP99.Message);
        Assert.Equal("p99 40 ms on `main` is within the old 10000 ms limit.", Xp001.Item(shortP99, "timeoutVerdict").Text);

        Finding longP99 = Assert.Single(new Xp002History().Baseline(Key(old), Passes(100, 12_000)).Run(Xp001.Modified(old, @new), [Changed(Xp001.Path)]));
        Assert.Equal("Timeout raised 3× (10 s → 30 s); p99 12 s over the last 100 runs.", longP99.Message);
    }

    [Fact]
    public void TheProblem1HistoryPassesTheHarnessOnEveryFixture()
    {
        // The facts fixtures with Problem 1's history and run: history never adds or changes a finding.
        foreach (string fixture in TimeoutLoosenedFixtureTests.Fixtures.Select(row => row.Data))
            _ = Problem1History(p99: 236).Ran(Problem1Key).Others(1.7).Run(Changes(fixture), [Changed(Problem1Path)]);
    }

    private static Xp002History Problem1History(double p99) =>
        new Xp002History().Baseline(Problem1Key, Problem1Window(p99), runs: 412);

    private static IReadOnlyList<TestChange> Problem1() => Changes("problem1-timeout");

    private static IReadOnlyList<TestChange> Changes(string fixture)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(RepositoryPaths.Combine("samples", "facts", fixture, "facts.json")));
        return TestChangeMatcher.Match(facts, CancellationToken.None).Changes;
    }
}
