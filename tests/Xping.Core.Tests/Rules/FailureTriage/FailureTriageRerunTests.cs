// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>Re-runs on this commit (Spec 032 §5) and their items (§10.2).</summary>
public sealed class FailureTriageRerunTests
{
    private static string[] Sources(Finding finding) =>
        [.. Items(finding, "rerunAttempts").Select(e => e.Data["source"].TextValue)];

    [Fact]
    public void AMixedCaptureResultIsFlaky()
    {
        Finding finding = One(
            Initial(Fail()),
            CaptureRerun(5, Fail(AttemptOrigin.XpingRerun, 2)),
            CaptureRerun(6, Pass(AttemptOrigin.XpingRerun, 3)));

        Assert.Equal("rerun/passedOnRerun/capture", Verdict(finding));
        Evidence reruns = Item(finding, "rerunAttempts");
        Assert.Equal("Re-run alone by `xping capture` 2 times: 1 passed, 1 failed, the same way.", reruns.Text);
        Assert.True(reruns.Data["alone"].BooleanValue);
    }

    [Fact]
    public void UnsignedFailuresOfOneOutcomeAreTheSame()
    {
        Finding same = One(Initial(Fail(), Fail(AttemptOrigin.FrameworkRetry, 2)));
        Assert.Equal(1, Item(same, "rerunAttempts").Data["sameFailure"].WholeNumberValue);
        Assert.Equal("Failed both runs on this commit, the same way: investigate.", same.Message);

        Finding other = One(Initial(Fail(), Exec(TestOutcome.Timeout, AttemptOrigin.FrameworkRetry, 2)));
        Assert.Equal(0, Item(other, "rerunAttempts").Data["sameFailure"].WholeNumberValue);
        Assert.Equal("Failed both runs on this commit: investigate.", other.Message);
    }

    [Fact]
    public void SignedFailuresCompareVersionDialectAndHash()
    {
        Finding same = One(Initial(Fail(signature: Signature()), Fail(AttemptOrigin.FrameworkRetry, 2, Signature())));
        Assert.Equal(1, Item(same, "rerunAttempts").Data["sameFailure"].WholeNumberValue);

        Finding other = One(Initial(Fail(signature: Signature()), Fail(AttemptOrigin.FrameworkRetry, 2, Signature("fedcba9876543210"))));
        Assert.Equal(0, Item(other, "rerunAttempts").Data["sameFailure"].WholeNumberValue);

        // One signed, one not: not the same failure.
        Finding half = One(Initial(Fail(signature: Signature()), Fail(AttemptOrigin.FrameworkRetry, 2)));
        Assert.Equal(0, Item(half, "rerunAttempts").Data["sameFailure"].WholeNumberValue);
    }

    [Fact]
    public void CapturesFirstRunRetriesAreFrameworkRetries() =>
        Assert.Equal(["frameworkRetry"], Sources(One(Job(CaptureProducer, 1, 0, Fail(), Fail(AttemptOrigin.FrameworkRetry, 2)))));

    [Fact]
    public void ACollidedEarlierAttemptIsNoReRun()
    {
        // Run attempt 1: two reports of one slot without times collide (Spec 023 §5.5).
        Finding finding = One(
            Job(Trx, 1, null, Pass()),
            Job(Trx, 1, null, Exec(TestOutcome.Passed, failure: null) with { Duration = TimeSpan.FromSeconds(1) }),
            Job(Trx, 2, 20, Fail()));

        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(finding));
        Assert.Empty(Items(finding, "rerunAttempts"));
    }

    [Fact]
    public void ASecondInitialInTheJobIsAJobRerun()
    {
        Finding finding = One(Job(Trx, 1, 0, Fail()), Job(Trx, 1, 5, Fail()));

        Assert.Equal("investigate/failedEveryRerun/jobRerun", Verdict(finding));
        Assert.Equal("Run once more in this job: 1 failed, the same way.", Item(finding, "rerunAttempts").Text);
    }

    [Fact]
    public void AnEarlierPassInTheJobCounts()
    {
        Finding finding = One(Job(Trx, 1, 0, Pass()), Job(Trx, 1, 5, Fail()));

        Assert.Equal("rerun/passedOnRerun/jobRerun", Verdict(finding));
        Assert.Equal("Failed, but passed on another run in this job: flaky, re-run.", finding.Message);
    }

    [Theory]
    [InlineData(CaptureProducer, 2, AttemptOrigin.XpingRerun, "capture")]
    [InlineData(Trx, 1, AttemptOrigin.Initial, "ciRerun")]
    [InlineData(Trx, 1, AttemptOrigin.FrameworkRetry, "ciRerun")]
    [InlineData(Trx, 2, AttemptOrigin.Initial, "jobRerun")]
    [InlineData(Trx, 2, AttemptOrigin.FrameworkRetry, "frameworkRetry")]
    [InlineData("xping-session", 2, AttemptOrigin.FrameworkRetry, "frameworkRetry")]
    [InlineData(Sdk, 2, AttemptOrigin.FrameworkRetry, "sdkRetry")]
    public void SourcesFollowOriginRunAttemptAndProducer(string producer, int runAttempt, AttemptOrigin origin, string source)
    {
        // The failure is run attempt 2's first initial; the other attempt is a failing re-run.
        Finding finding = One(
            Job(Trx, 2, 10, Fail()),
            Job(producer, runAttempt, runAttempt == 2 ? 15 : 0, Fail(origin, origin == AttemptOrigin.Initial ? 1 : 2)));

        Assert.Equal([source], Sources(finding));
    }

    [Fact]
    public void SourcesAreInStrengthOrder()
    {
        Finding finding = One(
            Job(Sdk, 2, 10, Fail(), Fail(AttemptOrigin.FrameworkRetry, 2)),
            Job(Trx, 2, 12, Fail(AttemptOrigin.FrameworkRetry, 3)),
            Job(Trx, 2, 14, Fail()),
            Job(CaptureProducer, 2, 16, Fail(AttemptOrigin.XpingRerun, 4)),
            Job(Trx, 1, 0, Fail()));

        Assert.Equal(["capture", "ciRerun", "jobRerun", "frameworkRetry", "sdkRetry"], Sources(finding));
        Assert.Equal("investigate/failedEveryRerun/capture", Verdict(finding));
        Assert.Equal("Failed all 6 runs on this commit, the same way: investigate.", finding.Message);
    }

    [Fact]
    public void NotCapturedNeedsCaptureElsewhere()
    {
        Finding alone = One(Initial(Fail()));
        Assert.Equal(
            "Not enough evidence: no re-run on this commit, and no history; run the tests through `xping capture`.",
            alone.Message);

        Finding passedOver = Assert.Single(
            Run(Initial(Fail(), Exec(TestOutcome.Failed, fqn: "Shop.Tests.CheckoutTests.Totals_Order")), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2))),
            f => Name(f).EndsWith("Totals_Order", StringComparison.Ordinal));
        Assert.Equal("Not enough evidence: `xping capture` didn't re-run it, and no history.", passedOver.Message);
    }

    [Fact]
    public void CiRerunTextsCountAttemptsAndRunAttempts()
    {
        // Run attempts 1 and 2 each failed, then passed on a framework retry; run attempt 3 failed.
        Finding finding = One(
            Job(Trx, 1, 0, Fail(), Pass(AttemptOrigin.FrameworkRetry, 2)),
            Job(Trx, 2, 10, Fail(), Pass(AttemptOrigin.FrameworkRetry, 2)),
            Job(Trx, 3, 20, Fail()));

        Evidence reruns = Item(finding, "rerunAttempts");
        Assert.Equal("Run 4 times in 2 other CI run attempts of this commit: 2 passed, 2 failed, the same way.", reruns.Text);
        Assert.Equal([1L, 2L], reruns.Data["runAttempts"].Items.Select(i => i.WholeNumberValue));
        Assert.Equal("rerun/passedOnRerun/ciRerun", Verdict(finding));
        Assert.Equal("Failed, but passed on another CI run attempt: flaky, re-run.", finding.Message);
    }

    [Fact]
    public void CiRerunTextCountsOnlyTheRunAttemptsItsDataCites()
    {
        // A session without a run attempt sorts lowest (Spec 023 §5.6): a CI re-run with no number to cite.
        Finding mixed = One(
            Job(Trx, null, 0, Fail()),
            Job(Trx, 1, 10, Fail()),
            Job(Trx, 2, 20, Fail()));
        Evidence reruns = Item(mixed, "rerunAttempts");
        Assert.Equal("Run 2 times in 1 other CI run attempt of this commit: 2 failed, the same way.", reruns.Text);
        Assert.Equal([1L], reruns.Data["runAttempts"].Items.Select(i => i.WholeNumberValue));

        Evidence unnumbered = Item(One(Job(Trx, null, 0, Fail()), Job(Trx, 2, 20, Fail())), "rerunAttempts");
        Assert.Equal("Run once in another CI run attempt of this commit: 1 failed, the same way.", unnumbered.Text);
        Assert.False(unnumbered.Data.ContainsKey("runAttempts"));
    }

    [Fact]
    public void EachSourceHasItsLead()
    {
        Assert.Equal(
            "Retried 2 times by the test framework: 2 failed, the same way.",
            Item(One(Initial(Fail(), Fail(AttemptOrigin.FrameworkRetry, 2), Fail(AttemptOrigin.FrameworkRetry, 3))), "rerunAttempts").Text);
        Assert.Equal(
            "Run once more in this job (SDK): 1 failed, the same way.",
            Item(One(Job(Sdk, 1, 0, Fail(), Fail(AttemptOrigin.FrameworkRetry, 2))), "rerunAttempts").Text);
        Assert.Equal(
            "Re-run alone by `xping capture` once: 1 passed.",
            Item(One(Initial(Fail()), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2))), "rerunAttempts").Text);
    }
}
