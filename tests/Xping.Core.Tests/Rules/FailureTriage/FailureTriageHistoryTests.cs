// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005History;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>History (Spec 032 §6) and the verdict rows that read it (§8 rows 2, 4, 6, 8–11).</summary>
public sealed class FailureTriageHistoryTests
{
    private static readonly FailureSignature SignatureA = Signature("a1a1a1a1a1a1a1a1");

    // 376 runs, 23 flaky, 6 of them in a window of 100.
    private static Xp005History FlakyHistory(string environment = Env, string? target = "net8.0", FailureSignature? signature = null) =>
        new Xp005History().Add(Fqn, 376, flaky: 23, window: Window(94, Repeat(6, FlakySample(signature))), environment: environment, target: target);

    private static Xp005History CleanHistory(int runs = 377, string environment = Env) =>
        new Xp005History().Add(Fqn, runs, environment: environment);

    private static Xp005History BrokenHistory(FailureSignature? signature = null) =>
        new Xp005History().Add(Fqn, 200, final: 3, window: Window(97, Repeat(3, FailSample(signature))), environment: Env);

    private static Finding With(Xp005History history, params TestSession[] sessions) => One(Inputs(sessions, baselines: history));

    private static Finding Linked(Xp005History history, FailureSignature? signature = null) =>
        One(Inputs([Initial(Fail(signature: signature))], [Change(TestChangeKind.Modified)], [], history));

    [Fact]
    public void Row2APassOnACleanTestIsNewlyFlaky()
    {
        Finding finding = With(CleanHistory(), Job(Trx, 1, 0, Pass()), Job(Trx, 2, 10, Fail()));

        Assert.Equal("investigate/newlyFlaky/ciRerun", Verdict(finding));
        Assert.Equal("Failed, but passed on another CI run attempt; it never failed in 377 runs on `main`: this change may have made it flaky.", finding.Message);
        Assert.Equal("Verdict: investigate, from another CI run attempt.", Item(finding, "triageVerdict").Text);
    }

    [Theory]
    [InlineData(29, "rerun/passedOnRerun/ciRerun")]
    [InlineData(30, "investigate/newlyFlaky/ciRerun")]
    public void NewlyFlakyNeedsMediumConfidence(int runs, string verdict) =>
        Assert.Equal(verdict, Verdict(With(CleanHistory(runs), Job(Trx, 1, 0, Pass()), Job(Trx, 2, 10, Fail()))));

    [Fact]
    public void Row4APassAloneOnAFlakyTestIsARerun()
    {
        Finding finding = With(FlakyHistory(), Initial(Fail()), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2)));

        Assert.Equal("rerun/passedAloneFlakyOnMain/capture", Verdict(finding));
        Assert.Equal("Passed when re-run alone and flaky on `main` (6.1 %): re-run.", finding.Message);
    }

    [Fact]
    public void Row6TrailingFinalFailuresAreMainBroken()
    {
        Finding finding = With(BrokenHistory(), Initial(Fail()));

        Assert.Equal("mainBroken/mainBroken/history", Verdict(finding));
        Assert.Equal("Already failing on `main`: its last 3 runs there failed.", finding.Message);
        Assert.Equal("Verdict: broken on `main`, from history on `main`.", Item(finding, "triageVerdict").Text);
        Assert.Single(Items(finding, "recentFailures"));
    }

    [Fact]
    public void OneTrailingFinalFailureIsNotMainBroken()
    {
        Xp005History history = new Xp005History().Add(Fqn, 200, final: 1, window: Window(99, FailSample()), environment: Env);

        Finding finding = With(history, Initial(Fail()));

        Assert.Equal("investigate/failsOnMain/history", Verdict(finding));
        Assert.Empty(Items(finding, "recentFailures"));
    }

    [Fact]
    public void MainBrokenSaysTheSameWayOnlyWhenEveryTrailingFailureMatches()
    {
        Assert.EndsWith("failed, the same way.", With(BrokenHistory(SignatureA), Initial(Fail(signature: SignatureA))).Message, StringComparison.Ordinal);
        Assert.EndsWith("failed.", With(BrokenHistory(Signature("ffffffffffffffff")), Initial(Fail(signature: SignatureA))).Message, StringComparison.Ordinal);
        Assert.EndsWith("failed.", With(BrokenHistory(), Initial(Fail())).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MainBrokenBeatsFailedEveryRerun()
    {
        Finding finding = With(BrokenHistory(), Initial(Fail(), Fail(AttemptOrigin.FrameworkRetry, 2)));

        Assert.Equal("mainBroken/mainBroken/history", Verdict(finding));
    }

    [Fact]
    public void Row8AFlakyTestTheChangeTouchesIsInvestigated()
    {
        Finding finding = Linked(FlakyHistory());

        Assert.Equal("investigate/flakyButLinked/history", Verdict(finding));
        Assert.Equal("Flaky on `main` (6.1 %), but this change touches it: investigate.", finding.Message);
    }

    [Fact]
    public void Row9AFlakyTestIsARerun()
    {
        Finding finding = With(FlakyHistory(), Initial(Fail()));

        Assert.Equal("rerun/flakyOnMain/history", Verdict(finding));

        // The link is unknown without the diff: no "not linked".
        Assert.Equal("Flaky on `main` (6.1 %): re-run.", finding.Message);
        Assert.Equal("Verdict: re-run, from history on `main`.", Item(finding, "triageVerdict").Text);
    }

    [Fact]
    public void Row10ACleanTestIsInvestigated()
    {
        Finding finding = With(CleanHistory(), Initial(Fail()));

        Assert.Equal("investigate/neverFailsOnMain/history", Verdict(finding));
        Assert.Equal("Never failed in 377 runs on `main`: investigate.", finding.Message);
    }

    [Fact]
    public void Row11RareFailuresAreInvestigated()
    {
        Finding finding = With(new Xp005History().Add(Fqn, 376, flaky: 23, environment: Env), Initial(Fail()));

        Assert.Equal("investigate/failsOnMain/history", Verdict(finding));
        Assert.Equal("23 of 376 runs on `main` failed first time (6.1 %), too rare or too long ago to call flaky: investigate.", finding.Message);
    }

    [Fact]
    public void ThisCommitBeatsHistory()
    {
        Assert.Equal("rerun/passedOnRerun/frameworkRetry", Verdict(With(BrokenHistory(), Initial(Fail(), Pass(AttemptOrigin.FrameworkRetry, 2)), Job(CaptureProducer, 1, 5, Fail()))));
        Assert.Equal("orderDependent/passedAlone/capture", Verdict(With(CleanHistory(), Initial(Fail()), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2)))));
        Assert.Equal("investigate/failedEveryRerun/capture", Verdict(With(FlakyHistory(), Initial(Fail()), CaptureRerun(5, Fail(AttemptOrigin.XpingRerun, 2)))));
    }

    [Fact]
    public void TheLinkMattersOnlyForFlakyOnMain()
    {
        Assert.Equal("investigate/flakyButLinked/history", Verdict(Linked(FlakyHistory())));
        Assert.Equal("investigate/neverFailsOnMain/history", Verdict(Linked(CleanHistory())));
        Assert.Equal("Never failed in 377 runs on `main`, and this change touches it: investigate.", Linked(CleanHistory()).Message);
        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(Linked(new Xp005History())));
    }

    [Fact]
    public void TheOwnEnvironmentWins()
    {
        Xp005History history = new Xp005History()
            .Add(Fqn, 10, environment: Env)
            .Add(Fqn, 376, flaky: 23, window: Window(94, Repeat(6, FlakySample())), environment: Ci);

        Finding finding = With(history, Initial(Fail()));

        Assert.Equal("investigate/neverFailsOnMain/history", Verdict(finding));
        Assert.Equal("Never failed in 10 runs on `main`: investigate (low confidence).", finding.Message);
        Assert.True(Item(finding, "failureHistory").Data["ownEnvironment"].BooleanValue);
    }

    [Fact]
    public void AnOwnHistoryBelowTheFloorFallsBackToAnotherEnvironment()
    {
        Xp005History history = new Xp005History()
            .Add(Fqn, 3, environment: Env)
            .Add(Fqn, 376, flaky: 23, window: Window(94, Repeat(6, FlakySample())), environment: Ci);

        Finding finding = With(history, Initial(Fail()));

        Assert.Equal("rerun/flakyOnMain/history", Verdict(finding));
        Assert.Equal(Ci, Item(finding, "failureHistory").Data["environmentKey"].TextValue);
        Assert.EndsWith("(history from another environment).", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingTargetMatchesAnyTarget()
    {
        Finding anyTarget = With(FlakyHistory(Ci, "net9.0"), Job(Trx, 1, 0, Exec(TestOutcome.Failed, target: null)));
        Assert.Equal("rerun/flakyOnMain/history", Verdict(anyTarget));
        Assert.Equal("net9.0", Item(anyTarget, "failureHistory").Data["target"].TextValue);

        Finding otherTarget = With(FlakyHistory(Ci, "net9.0"), Initial(Fail()));
        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(otherTarget));
        Assert.Contains("no history on `main`", otherTarget.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FlakyNeedsTheRateAndARecentRecovery()
    {
        // Below the 1 % floor, with a recent flaky run: too rare to call flaky.
        Xp005History rare = new Xp005History().Add(Fqn, 1000, flaky: 5, window: Window(99, FlakySample()), environment: Env);
        Assert.Equal("investigate/failsOnMain/history", Verdict(With(rare, Initial(Fail()))));

        // At the floor: flaky.
        Xp005History floor = new Xp005History().Add(Fqn, 1000, flaky: 10, window: Window(99, FlakySample()), environment: Env);
        Assert.Equal("rerun/flakyOnMain/history", Verdict(With(floor, Initial(Fail()))));

        // Final failures in the window aren't recoveries.
        Xp005History final = new Xp005History().Add(Fqn, 376, final: 23, window: Window(99, FailSample()), environment: Env);
        Finding finalFinding = With(final, Initial(Fail()));
        Assert.Equal("investigate/failsOnMain/history", Verdict(finalFinding));
        Assert.EndsWith(", none passed on retry: investigate.", finalFinding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SignaturesCompareOnlyWhenComparable()
    {
        // Unsigned failure: nothing to match.
        Assert.Empty(Items(With(FlakyHistory(signature: SignatureA), Initial(Fail())), "signatureHistory"));

        // Unsigned history: nothing to match against.
        Assert.Empty(Items(With(FlakyHistory(), Initial(Fail(signature: SignatureA))), "signatureHistory"));

        // A window below the floor isn't compared.
        Xp005History thin = new Xp005History().Add(Fqn, 376, flaky: 23, window: [.. Window(2, FlakySample(SignatureA))], environment: Env);
        Assert.Empty(Items(With(thin, Initial(Fail(signature: SignatureA))), "signatureHistory"));

        Evidence seen = Item(With(FlakyHistory(signature: SignatureA), Initial(Fail(signature: SignatureA))), "signatureHistory");
        Assert.Equal("6 of the 6 failures in the last 100 runs on `main` failed the same way.", seen.Text);
        Assert.Equal(100, seen.Data["window"].WholeNumberValue);
        Assert.True(seen.Data["ownEnvironment"].BooleanValue);
        Assert.Equal(Env, seen.Data["environmentKey"].TextValue);
    }

    [Fact]
    public void HistoryMatchingNeedsASignature()
    {
        // Unsigned on both sides: never "the same failure" against history (§2), so still "new or nothing to compare".
        Finding finding = Linked(FlakyHistory());

        Assert.Empty(Items(finding, "signatureHistory"));
        Assert.DoesNotContain("the failure is new", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASharedGroupReadsNoHistory()
    {
        Finding finding = With(
            FlakyHistory(),
            Initial(Exec(TestOutcome.Failed), Exec(TestOutcome.Passed, assembly: "Shop.Tests.Legacy")));

        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(finding));
        Assert.Contains("no history for this name", finding.Message, StringComparison.Ordinal);
        Assert.Null(finding.HistoryConfidence);
    }

    [Fact]
    public void AnIndistinctGroupReadsNoHistory()
    {
        Finding finding = With(FlakyHistory(), Initial(Exec(TestOutcome.Failed), Exec(TestOutcome.Failed, assembly: "Shop.Tests.Legacy")));

        Assert.Equal("insufficientEvidence/indistinct/none", Verdict(finding));
        Assert.DoesNotContain(finding.Evidence, e => e.Source == EvidenceSource.History);
        Assert.Null(finding.HistoryConfidence);
    }

    [Fact]
    public void HistoryIsCitedEvenWhenThisCommitDecides()
    {
        Finding finding = With(FlakyHistory(), Initial(Fail()), CaptureRerun(5, Fail(AttemptOrigin.XpingRerun, 2)));

        Assert.Equal("investigate/failedEveryRerun/capture", Verdict(finding));
        Assert.Single(Items(finding, "failureHistory"));
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.High, 376), finding.HistoryConfidence);

        // The message doesn't use history: no suffix.
        Assert.Equal("Failed both runs on this commit, the same way: investigate.", finding.Message);
    }

    [Fact]
    public void HistoryConfidenceIsTheWeakest()
    {
        // 2000 lifetime runs (high), a window of 20 (low) cited by recentFailures.
        Xp005History history = new Xp005History().Add(Fqn, 2000, final: 3, window: Window(17, Repeat(3, FailSample())), environment: Env);

        Finding finding = With(history, Initial(Fail()));

        Assert.Equal("mainBroken/mainBroken/history", Verdict(finding));
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Low, 20), finding.HistoryConfidence);
        Assert.Equal("Already failing on `main`: its last 3 runs there failed (low confidence).", finding.Message);
    }

    [Fact]
    public void EvidenceIsInTheDocumentedOrderWithHistory()
    {
        Finding finding = One(Inputs(
            [Initial(Fail(signature: SignatureA), Fail(AttemptOrigin.FrameworkRetry, 2, SignatureA))],
            [Change(TestChangeKind.Modified)],
            [],
            BrokenHistory(SignatureA)));

        Assert.Equal(["testFailed", "rerunAttempts", "changeLink", "failureHistory", "recentFailures", "signatureHistory", "triageVerdict"], Kinds(finding));
    }

    [Fact]
    public void ALongBranchNameCutsOnlyTheSuffix()
    {
        string branch = new('b', 80);
        Xp005History history = new Xp005History(branch).Add(Fqn, 376, flaky: 23, window: Window(94, Repeat(6, FlakySample())), environment: Ci);

        Finding finding = One(Inputs([Initial(Fail())], [], [], history));

        Assert.True(finding.Message.Length <= FindingText.MaxSentenceLength);
        Assert.StartsWith($"Flaky on `{branch}` (6.1 %), not linked to this change: re-run", finding.Message, StringComparison.Ordinal);
        Assert.False(Item(finding, "failureHistory").Data["ownEnvironment"].BooleanValue);
    }
}
