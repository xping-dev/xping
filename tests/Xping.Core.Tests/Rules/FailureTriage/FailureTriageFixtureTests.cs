// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>The result fixtures of Spec 032 §13.1, assembled by <c>RunAssembler</c> and triaged.</summary>
public sealed class FailureTriageFixtureTests
{
    public static TheoryData<string> Cases() => [.. Fixtures()];

    private static IReadOnlyList<Finding> RunFixture(string fixture) => Run(Inputs(FixtureSessions(fixture)));

    [Fact]
    public void EveryFixtureOfTheSpecIsThere() =>
        Assert.Equal(
            ["capture-failed", "capture-mixed", "capture-passed", "capture-skipped", "ci-attempts", "framework-retry", "two-assemblies/both-fail", "two-assemblies/one-fails"],
            Fixtures());

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryFixtureIsWellFormedDeterministicAndHistoryInvariant(string fixture)
    {
        RuleInputs inputs = Inputs(FixtureSessions(fixture));

        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
    }

    [Fact]
    public void TheCaptureFixturesGiveTheirVerdicts()
    {
        Finding passed = Assert.Single(RunFixture("capture-passed"));
        Assert.Equal("orderDependent/passedAlone/capture", Verdict(passed));
        Assert.Equal("Passed when re-run alone: flaky, or depends on test order or shared state.", passed.Message);

        Finding failed = Assert.Single(RunFixture("capture-failed"));
        Assert.Equal("investigate/failedEveryRerun/capture", Verdict(failed));
        Assert.Equal("Failed all 3 runs on this commit, the same way: investigate.", failed.Message);

        Finding mixed = Assert.Single(RunFixture("capture-mixed"));
        Assert.Equal("rerun/passedOnRerun/capture", Verdict(mixed));
        Assert.Equal("Failed, but passed on a re-run by `xping capture`: flaky, re-run.", mixed.Message);
    }

    [Fact]
    public void ATestCaptureSkippedHasNoEvidenceAndSaysSo()
    {
        IReadOnlyList<Finding> findings = RunFixture("capture-skipped");

        Assert.Equal(2, findings.Count);
        Finding first = Assert.Single(findings, f => Name(f).EndsWith("Applies_Voucher", StringComparison.Ordinal));
        Assert.Equal("orderDependent/passedAlone/capture", Verdict(first));
        Finding second = Assert.Single(findings, f => Name(f).EndsWith("Totals_Order", StringComparison.Ordinal));
        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(second));
        Assert.Equal("Not enough evidence: `xping capture` didn't re-run it, and no history.", second.Message);
        Assert.Equal("Timed out.", Item(second, "testFailed").Text);
    }

    [Fact]
    public void AFrameworkRetryFixtureGivesFailedEveryRerunAndNoFindingForTheRescuedTest()
    {
        Finding finding = Assert.Single(RunFixture("framework-retry"));

        Assert.Equal("com.acme.shop.CheckoutTest.appliesVoucher", Name(finding));
        Assert.Equal("investigate/failedEveryRerun/frameworkRetry", Verdict(finding));
        Assert.Equal("Failed both runs on this commit, the same way: investigate.", finding.Message);
        Assert.Equal("Retried once by the test framework: 1 failed, the same way.", Item(finding, "rerunAttempts").Text);
    }

    [Fact]
    public void AJUnitTestWithoutAFileHasNoLocation() =>
        Assert.Empty(Assert.Single(RunFixture("framework-retry")).Locations);

    [Fact]
    public void TwoAssembliesWithOneKeyAreSharedOrIndistinct()
    {
        Finding shared = Assert.Single(RunFixture("two-assemblies/one-fails"));
        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(shared));
        Assert.Equal("Billing.Tests", Item(shared, "testFailed").Data["assembly"].TextValue);

        Finding indistinct = Assert.Single(RunFixture("two-assemblies/both-fail"));
        Assert.Equal("insufficientEvidence/indistinct/none", Verdict(indistinct));
        Assert.Equal(
            ["Billing.Tests", "Billing.Tests.Legacy"],
            Items(indistinct, "testFailed").Select(e => e.Data["assembly"].TextValue));
    }

    [Fact]
    public void ASharedFixtureSaysItHasNoHistoryForThisName()
    {
        RuleInputs inputs = Inputs(FixtureSessions("two-assemblies/one-fails")) with { Baselines = new EmptyBaselines() };

        Finding shared = Assert.Single(RuleHarness.Evaluate(Rule, inputs));

        Assert.Equal(
            "Not enough evidence: no re-run on this commit, and no history for this name; run the tests through `xping capture`.",
            shared.Message);
    }

    [Fact]
    public void TheCiAttemptsFixtureFailedEveryCiRerun()
    {
        Finding finding = Assert.Single(RunFixture("ci-attempts"));

        Assert.Equal("investigate/failedEveryRerun/ciRerun", Verdict(finding));
        Assert.Equal("Failed both runs on this commit, the same way: investigate.", finding.Message);
        Evidence reruns = Item(finding, "rerunAttempts");
        Assert.Equal("Run once in 1 other CI run attempt of this commit: 1 failed, the same way.", reruns.Text);
        Assert.Equal([1L], reruns.Data["runAttempts"].Items.Select(i => i.WholeNumberValue));
        Assert.Equal(2, Item(finding, "testFailed").Data["runAttempt"].WholeNumberValue);
    }

    [Fact]
    public void ACaptureFixtureLocatesTheTestFromItsSession()
    {
        Finding finding = Assert.Single(RunFixture("capture-passed"));

        FindingLocation location = Assert.Single(finding.Locations);
        Assert.Equal("tests/Shop.Tests/CheckoutTests.cs", location.Path);
        Assert.Equal(31, location.Span!.Line);
    }

    private sealed class EmptyBaselines : IBaselineSource
    {
        public string Branch => "main";

        public TestBaseline? Find(string testKey, string environmentKey, string? target) => null;

        public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys) => [];
    }
}
