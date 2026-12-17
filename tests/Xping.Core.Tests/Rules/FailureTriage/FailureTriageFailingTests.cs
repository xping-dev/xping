// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>Which groups fail, and ambiguous groups (Spec 032 §4).</summary>
public sealed class FailureTriageFailingTests
{
    [Fact]
    public void ALastStepAttemptFailureFails()
    {
        Finding finding = One(Initial(Pass(), Exec(TestOutcome.Failed, AttemptOrigin.FrameworkRetry, 2)));

        Assert.Equal(2, Item(finding, "testFailed").Data["attempt"].WholeNumberValue);
    }

    [Fact]
    public void AFrameworkRescueIsNoFinding() =>
        Assert.Empty(Run(Initial(Fail(), Pass(AttemptOrigin.FrameworkRetry, 2))));

    [Fact]
    public void ACapturePassStillFails() =>
        Assert.Single(Run(Initial(Fail()), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2))));

    [Fact]
    public void AnEarlierCiFailureThatPassedInRIsNoFinding() =>
        Assert.Empty(Run(Job(Trx, 1, 0, Fail()), Job(Trx, 2, 20, Pass())));

    [Fact]
    public void NoneOutcomesAreIgnored()
    {
        // A skipped retry after the failure isn't the last step attempt: the failure is.
        Finding finding = One(Initial(Fail(), Exec(TestOutcome.Skipped, AttemptOrigin.FrameworkRetry, 2)));
        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(finding));
        Assert.Empty(Items(finding, "rerunAttempts"));

        Assert.Empty(Run(Initial(Exec(TestOutcome.Skipped), Exec(TestOutcome.NotExecuted, AttemptOrigin.FrameworkRetry, 2))));
    }

    [Fact]
    public void TimeoutsFail()
    {
        Finding finding = One(Initial(Exec(TestOutcome.Timeout, failure: new Failure { ExceptionType = "System.TimeoutException", Site = FailureSite.TestSetup })));

        Evidence failed = Item(finding, "testFailed");
        Assert.Equal("timeout", failed.Data["outcome"].TextValue);
        Assert.Equal("Timed out in setup.", failed.Text);
    }

    [Fact]
    public void OneFindingPerEnvironmentAndTarget()
    {
        IReadOnlyList<Finding> findings = Run(
            Job(Trx, 1, 0, "linux", Exec(TestOutcome.Failed), Exec(TestOutcome.Failed, target: "net9.0")),
            Job(Trx, 1, 2, "windows", Exec(TestOutcome.Failed), Exec(TestOutcome.Failed, target: "net9.0")));

        Assert.Equal(4, findings.Count);
        Assert.Equal(4, findings.Select(f => f.Id).Distinct().Count());
        Assert.Contains(findings, f => f.Discriminator == "linux\nnet8.0");
        Assert.Contains(findings, f => f.Discriminator == "windows\nnet9.0");
    }

    [Fact]
    public void ATestWithoutATargetIsDiscriminatedByItsEnvironmentAlone() =>
        Assert.Equal(Env, One(Initial(Exec(TestOutcome.Failed, target: null))).Discriminator);

    [Fact]
    public void IndistinctAttemptsGiveIndistinct()
    {
        Finding finding = One(Initial(Exec(TestOutcome.Failed, indistinct: true)), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2)));

        Assert.Equal("insufficientEvidence/indistinct/none", Verdict(finding));
        Assert.Equal("Not enough evidence: this run has results under this name that can't be told apart.", finding.Message);
        Assert.Empty(Items(finding, "rerunAttempts"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DemotedCasesSharingOneKeyAreIndistinct(bool failingLast)
    {
        // A theory whose cases a producer demoted to the method's key: one case fails beside two that pass.
        TestExecution[] cases = [Exec(TestOutcome.Passed), Exec(TestOutcome.Passed)];
        TestExecution[] first = failingLast ? [.. cases, Exec(TestOutcome.Failed)] : [Exec(TestOutcome.Failed), .. cases];

        Finding finding = One(Initial(first), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2)));

        Assert.Equal("insufficientEvidence/indistinct/none", Verdict(finding));
        Assert.Empty(Items(finding, "rerunAttempts"));
    }

    [Fact]
    public void AnIndistinctTestFailsWhenAnyStepAttemptFailed() =>
        Assert.Equal(
            "insufficientEvidence/indistinct/none",
            Verdict(One(Initial(Exec(TestOutcome.Failed, indistinct: true), Exec(TestOutcome.Passed, AttemptOrigin.FrameworkRetry, 2, indistinct: true)))));

    [Fact]
    public void TwoFailingAssembliesWithOneKeyAreIndistinct()
    {
        Finding finding = One(Initial(Exec(TestOutcome.Failed), Exec(TestOutcome.Failed, assembly: "Shop.Tests.Legacy")));

        Assert.Equal("insufficientEvidence/indistinct/none", Verdict(finding));
    }

    [Fact]
    public void AnIndistinctGroupHasOneTestFailedPerFailingTest()
    {
        Finding finding = One(Initial(
            Exec(TestOutcome.Failed, assembly: "Shop.Tests.Legacy", failure: new Failure { ExceptionType = "System.IO.IOException" }),
            Exec(TestOutcome.Failed),
            Exec(TestOutcome.Passed, assembly: "Shop.Tests.Other")));

        Evidence[] failed = Items(finding, "testFailed");
        Assert.Equal(["Shop.Tests", "Shop.Tests.Legacy"], failed.Select(e => e.Data["assembly"].TextValue));
        Assert.Equal(["Failed.", "Failed with `System.IO.IOException`."], failed.Select(e => e.Text));
        Assert.Equal(["testFailed", "testFailed", "triageVerdict"], Kinds(finding));
    }

    [Fact]
    public void AnIndistinctGroupCitesNoHistory()
    {
        Finding finding = One(Initial(Exec(TestOutcome.Failed), Exec(TestOutcome.Failed, assembly: "Shop.Tests.Legacy")));

        Assert.DoesNotContain(finding.Evidence, e => e.Source == EvidenceSource.History);
        Assert.Null(finding.HistoryConfidence);
    }

    [Fact]
    public void OneFailingAssemblyKeepsItsReRunsButNoHistory()
    {
        Finding finding = One(
            Initial(Exec(TestOutcome.Failed), Exec(TestOutcome.Passed, assembly: "Shop.Tests.Legacy")),
            CaptureRerun(5, Exec(TestOutcome.Passed, AttemptOrigin.XpingRerun, 2)));

        Assert.Equal("orderDependent/passedAlone/capture", Verdict(finding));
        Assert.Equal("Shop.Tests", Item(finding, "testFailed").Data["assembly"].TextValue);
        Assert.Single(Items(finding, "rerunAttempts"));
    }

    [Fact]
    public void ARescuedAssemblyBesideAPassingOneIsNoFinding() =>
        Assert.Empty(Run(Initial(
            Exec(TestOutcome.Failed),
            Exec(TestOutcome.Passed, AttemptOrigin.FrameworkRetry, 2),
            Exec(TestOutcome.Passed, assembly: "Shop.Tests.Legacy"))));
}
