// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>The verdict rows without history (Spec 032 §8 rows 1, 3, 5, 7, 12).</summary>
public sealed class FailureTriageVerdictTests
{
    [Fact]
    public void Row1AnIndistinctGroupHasInsufficientEvidence() =>
        Assert.Equal(
            "insufficientEvidence/indistinct/none",
            Verdict(One(Initial(Exec(TestOutcome.Failed), Exec(TestOutcome.Failed, assembly: "Other.Tests")))));

    [Fact]
    public void Row3APassInOrderIsARerun()
    {
        Finding finding = One(Job(Trx, 1, 0, Pass()), Job(Trx, 2, 10, Fail()));

        Assert.Equal("rerun/passedOnRerun/ciRerun", Verdict(finding));
        Assert.Equal("Verdict: re-run, from another CI run attempt.", Item(finding, "triageVerdict").Text);
    }

    [Fact]
    public void Row5APassAloneIsOrderDependent()
    {
        Finding finding = One(Initial(Fail()), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2)));

        Assert.Equal("orderDependent/passedAlone/capture", Verdict(finding));
        Assert.Equal("Verdict: order-dependent, from `xping capture`.", Item(finding, "triageVerdict").Text);
    }

    [Fact]
    public void Row7FailingEveryRerunIsInvestigate()
    {
        Finding finding = One(Initial(Fail(), Fail(AttemptOrigin.FrameworkRetry, 2), Fail(AttemptOrigin.FrameworkRetry, 3)));

        Assert.Equal("investigate/failedEveryRerun/frameworkRetry", Verdict(finding));
        Assert.Equal("Failed all 3 runs on this commit, the same way: investigate.", finding.Message);
        Assert.Equal("Verdict: investigate, from framework retries.", Item(finding, "triageVerdict").Text);
    }

    [Fact]
    public void Row12NothingIsInsufficientEvidence()
    {
        Finding finding = One(Initial(Fail()));

        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(finding));
        Assert.Equal("Verdict: not enough evidence.", Item(finding, "triageVerdict").Text);
    }

    [Fact]
    public void APassInOrderBeatsAPassAlone()
    {
        Finding finding = One(
            Job(Trx, 1, 0, Pass()),
            Job(CaptureProducer, 2, 10, Fail()),
            Job(CaptureProducer, 2, 15, Pass(AttemptOrigin.XpingRerun, 2)));

        Assert.Equal("rerun/passedOnRerun/ciRerun", Verdict(finding));
    }

    [Fact]
    public void APassAnywhereBeatsFailedReruns()
    {
        Finding finding = One(
            Job(Trx, 1, 0, Fail()),
            Job(Sdk, 2, 10, Pass()),
            Job(Sdk, 2, 15, Fail(), Fail(AttemptOrigin.FrameworkRetry, 2)));

        // The decisive source is the strongest with a pass, not the strongest with a re-run.
        Assert.Equal("rerun/passedOnRerun/jobRerun", Verdict(finding));
    }

    [Theory]
    [InlineData("capture", "from `xping capture`")]
    [InlineData("ciRerun", "from another CI run attempt")]
    [InlineData("jobRerun", "from another run in this job")]
    [InlineData("frameworkRetry", "from framework retries")]
    [InlineData("sdkRetry", "from SDK retries")]
    public void EveryVerdictNamesItsSource(string source, string words)
    {
        TestSession[] sessions = source switch
        {
            "capture" => [Initial(Fail()), CaptureRerun(5, Fail(AttemptOrigin.XpingRerun, 2))],
            "ciRerun" => [Job(Trx, 1, 0, Fail()), Job(Trx, 2, 10, Fail())],
            "jobRerun" => [Job(Trx, 1, 0, Fail()), Job(Trx, 1, 5, Fail())],
            "frameworkRetry" => [Job(Trx, 1, 0, Fail(), Fail(AttemptOrigin.FrameworkRetry, 2))],
            _ => [Job(Sdk, 1, 0, Fail(), Fail(AttemptOrigin.FrameworkRetry, 2))],
        };

        Finding finding = One(sessions);

        Assert.Equal($"investigate/failedEveryRerun/{source}", Verdict(finding));
        Assert.Equal($"Verdict: investigate, {words}.", Item(finding, "triageVerdict").Text);
    }

    [Theory]
    [InlineData("capture", "a re-run by `xping capture`")]
    [InlineData("ciRerun", "another CI run attempt")]
    [InlineData("jobRerun", "another run in this job")]
    [InlineData("frameworkRetry", "a framework retry")]
    [InlineData("sdkRetry", "a retry")]
    public void APassedRerunNamesItsRetry(string source, string retry)
    {
        TestSession[] sessions = source switch
        {
            "capture" => [Initial(Fail()), CaptureRerun(5, Fail(AttemptOrigin.XpingRerun, 2)), CaptureRerun(6, Pass(AttemptOrigin.XpingRerun, 3))],
            "ciRerun" => [Job(Trx, 1, 0, Pass()), Job(Trx, 2, 10, Fail())],
            "jobRerun" => [Job(Trx, 1, 0, Pass()), Job(Trx, 1, 5, Fail())],
            "frameworkRetry" => [Job(Trx, 1, 0, Fail(), Pass(AttemptOrigin.FrameworkRetry, 2)), Job(Trx, 1, 5, Fail())],
            _ => [Job(Sdk, 1, 0, Pass(AttemptOrigin.FrameworkRetry, 2)), Job(Trx, 1, 5, Fail())],
        };

        Finding finding = One(sessions);

        Assert.Equal(source, Item(finding, "triageVerdict").Data["source"].TextValue);
        Assert.Equal($"Failed, but passed on {retry}: flaky, re-run.", finding.Message);
    }
}
