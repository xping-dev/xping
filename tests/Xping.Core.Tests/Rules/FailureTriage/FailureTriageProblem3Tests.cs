// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005History;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>Pre-spec §4 Problem 3 built in code, and its variants (Spec 032 §13.2).</summary>
public sealed class FailureTriageProblem3Tests
{
    private const string Laptop = "macos-arm64";
    private const string Tax = "Billing.Tests.TaxRoundingTests.Rounds_HalfEven";
    private const string Fee = "Billing.Tests.FeeCalculatorTests.Adds_Surcharge";
    private const string TaxFile = "tests/Billing.Tests/TaxRoundingTests.cs";
    private const string Elsewhere = " (history from another environment).";

    private static readonly FailureSignature SignatureA = Signature("a1a1a1a1a1a1a1a1");
    private static readonly FailureSignature SignatureB = Signature("b2b2b2b2b2b2b2b2");

    // Both fail without a signature unless one is given; the second has no source file.
    private static TestSession Local(FailureSignature? taxSignature = null) => Job(
        Trx,
        null,
        0,
        Laptop,
        Exec(TestOutcome.Failed, fqn: Tax, assembly: "Billing.Tests", target: null, file: TaxFile, failure: new Failure { Signature = taxSignature }),
        Exec(TestOutcome.Failed, fqn: Fee, assembly: "Billing.Tests", target: null));

    private static RuleInputs Problem3(Xp005History history, IReadOnlyList<TestChange>? changes = null, FailureSignature? taxSignature = null) =>
        Inputs([Local(taxSignature)], changes ?? [], [Production("src/Billing/FeeCalculator.cs")], history);

    // 376 runs, 23 flaky, 6 of them in a window of 100.
    private static Xp005History Flaky(Xp005History history, string environment = Ci, FailureSignature? signature = null) =>
        history.Add(Tax, 376, flaky: 23, window: Window(94, Repeat(6, FlakySample(signature))), environment: environment, target: null);

    private static Xp005History Clean(Xp005History history, string environment = Ci) =>
        history.Add(Fee, 377, environment: environment, target: null);

    private static (Finding Tax, Finding Fee) Both(RuleInputs inputs)
    {
        IReadOnlyList<Finding> findings = Run(inputs);
        Assert.Equal(2, findings.Count);
        return (Assert.Single(findings, f => Name(f) == Tax), Assert.Single(findings, f => Name(f) == Fee));
    }

    private static Finding TaxOnly(Xp005History history, IReadOnlyList<TestChange>? changes = null, FailureSignature? taxSignature = null) =>
        Both(Problem3(history, changes, taxSignature)).Tax;

    [Fact]
    public void ALocalRunCitesACiEnvironment()
    {
        (Finding tax, Finding fee) = Both(Problem3(Clean(Flaky(new Xp005History()))));

        Assert.Equal("rerun/flakyOnMain/history", Verdict(tax));
        Assert.Equal("Flaky on `main` (6.1 %), not linked to this change: re-run" + Elsewhere, tax.Message);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.High, 376), tax.HistoryConfidence);
        Assert.False(Item(tax, "failureHistory").Data["ownEnvironment"].BooleanValue);
        Assert.Equal(Ci, Item(tax, "failureHistory").Data["environmentKey"].TextValue);

        Assert.Equal("investigate/neverFailsOnMain/history", Verdict(fee));
        Assert.Equal("Never failed in 377 runs on `main`, and this change touches it: investigate" + Elsewhere, fee.Message);
        Assert.Equal("namesChangedFile", Item(fee, "changeLink").Data["link"].TextValue);
        Assert.Empty(fee.Locations);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.High, 377), fee.HistoryConfidence);

        // No signature: nothing to compare with main.
        Assert.Empty(Items(tax, "signatureHistory"));
        Assert.Empty(Items(fee, "signatureHistory"));
    }

    [Fact]
    public void TheOwnEnvironmentHasNoSuffix()
    {
        (Finding tax, Finding fee) = Both(Problem3(Clean(Flaky(new Xp005History(), Laptop), Laptop)));

        Assert.Equal("Flaky on `main` (6.1 %), not linked to this change: re-run.", tax.Message);
        Assert.Equal("Never failed in 377 runs on `main`, and this change touches it: investigate.", fee.Message);
        Assert.True(Item(tax, "failureHistory").Data["ownEnvironment"].BooleanValue);
    }

    [Fact]
    public void AWindowThatIsTheLifetimeIsStillFlaky()
    {
        Finding tax = TaxOnly(new Xp005History().Add(Tax, 100, flaky: 6, window: Window(94, Repeat(6, FlakySample())), target: null));

        Assert.Equal("rerun/flakyOnMain/history", Verdict(tax));
        Assert.DoesNotContain("never failed", tax.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ALinkedFlakyTestWithANewFailureIsInvestigated()
    {
        TestChange change = Change(TestChangeKind.Modified, Tax, TaxFile);

        Finding tax = TaxOnly(Flaky(new Xp005History(), signature: SignatureB), [change], SignatureA);

        Assert.Equal("investigate/flakyButLinked/history", Verdict(tax));
        Assert.Equal("Flaky on `main` (6.1 %), but this change touches it and the failure is new: investigate" + Elsewhere, tax.Message);
        Evidence signatures = Item(tax, "signatureHistory");
        Assert.Equal("None of the 6 failures in the last 100 runs on `main` failed this way.", signatures.Text);
        Assert.Equal(0, signatures.Data["matches"].WholeNumberValue);
    }

    [Fact]
    public void ALinkedFlakyTestWithAFailureSeenOnMainIsARerun()
    {
        TestChange change = Change(TestChangeKind.Modified, Tax, TaxFile);
        Xp005History history = new Xp005History().Add(
            Tax,
            376,
            flaky: 23,
            window: Window(94, [.. Repeat(4, FlakySample(SignatureA)), .. Repeat(2, FlakySample(SignatureB))]),
            target: null);

        Finding tax = TaxOnly(history, [change], SignatureA);

        Assert.Equal("rerun/flakyOnMain/history", Verdict(tax));
        Assert.Equal("Flaky on `main` (6.1 %), same failure as there: re-run" + Elsewhere, tax.Message);
        Assert.Equal("4 of the 6 failures in the last 100 runs on `main` failed the same way.", Item(tax, "signatureHistory").Text);
    }

    [Fact]
    public void TrailingFinalFailuresAreMainBroken()
    {
        Xp005History history = new Xp005History().Add(Tax, 376, flaky: 23, final: 3, window: Window(91, [.. Repeat(6, FlakySample()), .. Repeat(3, FailSample(SignatureA))]), target: null);

        Finding tax = TaxOnly(history, taxSignature: SignatureA);

        Assert.Equal("mainBroken/mainBroken/history", Verdict(tax));
        Assert.Equal("Already failing on `main`: its last 3 runs there failed, the same way" + Elsewhere, tax.Message);
        Evidence recent = Item(tax, "recentFailures");
        Assert.Equal(3, recent.Data["trailingFinalFailures"].WholeNumberValue);
        Assert.False(recent.Data["ownEnvironment"].BooleanValue);
        Assert.Equal(["testFailed", "failureHistory", "recentFailures", "signatureHistory", "triageVerdict"], Kinds(tax));
    }

    [Fact]
    public void FlakinessThatStoppedIsFailsOnMain()
    {
        Finding tax = TaxOnly(new Xp005History().Add(Tax, 376, flaky: 23, target: null));

        Assert.Equal("investigate/failsOnMain/history", Verdict(tax));
        Assert.Equal("23 of 376 runs on `main` failed first time (6.1 %), too rare or too long ago to call flaky: investigate" + Elsewhere, tax.Message);
    }

    [Fact]
    public void OldFinalFailuresAreFailsOnMain()
    {
        Finding tax = TaxOnly(new Xp005History().Add(Tax, 2000, final: 1, target: null));

        Assert.Equal("investigate/failsOnMain/history", Verdict(tax));
        Assert.StartsWith("1 of 2000 runs on `main` failed first time (", tax.Message, StringComparison.Ordinal);
        Assert.EndsWith(", none passed on retry: investigate" + Elsewhere, tax.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThinHistoryIsLowConfidence()
    {
        Finding tax = TaxOnly(new Xp005History().Add(Tax, 20, flaky: 2, window: Window(18, Repeat(2, FlakySample())), target: null));

        Assert.Equal("rerun/flakyOnMain/history", Verdict(tax));
        Assert.Equal("Flaky on `main` (10 %), not linked to this change: re-run (low confidence; history from another environment).", tax.Message);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Low, 20), tax.HistoryConfidence);
    }

    [Fact]
    public void HistoryBelowTheFloorIsTooLittle()
    {
        Finding tax = TaxOnly(new Xp005History().Add(Tax, 4, flaky: 1, window: Window(3, FlakySample()), target: null));

        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(tax));
        Assert.Equal("Not enough evidence: no re-run on this commit, and too little history on `main`; run the tests through `xping capture`.", tax.Message);
        Assert.Null(tax.HistoryConfidence);
        Assert.DoesNotContain(tax.Evidence, e => e.Source == EvidenceSource.History);
    }

    [Fact]
    public void AFailingEnvironmentIsNeverHiddenByACleanOne()
    {
        Xp005History history = Flaky(new Xp005History().Add(Tax, 900, environment: "a-clean-env", target: null), "z-failing-env");

        Finding tax = TaxOnly(history);

        Assert.Equal("rerun/flakyOnMain/history", Verdict(tax));
        Assert.Equal("z-failing-env", Item(tax, "failureHistory").Data["environmentKey"].TextValue);
    }

    [Fact]
    public void BelowTheFloorFailuresCiteNothing()
    {
        Xp005History history = new Xp005History()
            .Add(Tax, 900, environment: "a-clean-env", target: null)
            .Add(Tax, 4, flaky: 1, window: Window(3, FlakySample()), environment: "b-thin-env", target: null);

        Finding tax = TaxOnly(history);

        Assert.Equal("insufficientEvidence/noEvidence/none", Verdict(tax));
        Assert.Equal("Not enough evidence: no re-run on this commit, and history on `main` disagrees across environments; run the tests through `xping capture`.", tax.Message);
        Assert.Null(tax.HistoryConfidence);
    }

    [Fact]
    public void ACleanPickCitesTheEnvironmentWithTheMostRuns()
    {
        Xp005History history = new Xp005History()
            .Add(Tax, 40, environment: "a-env", target: null)
            .Add(Tax, 400, environment: "b-env", target: null)
            .Add(Tax, 3, environment: "c-env", target: null);

        Finding tax = TaxOnly(history);

        Assert.Equal("investigate/neverFailsOnMain/history", Verdict(tax));
        Assert.Equal("b-env", Item(tax, "failureHistory").Data["environmentKey"].TextValue);
    }

    [Fact]
    public void TiesGoToTheFirstEnvironment()
    {
        Xp005History history = Flaky(Flaky(new Xp005History(), "b-env"), "a-env");

        Assert.Equal("a-env", Item(TaxOnly(history), "failureHistory").Data["environmentKey"].TextValue);
    }

    [Fact]
    public void ACapturePassWithFlakyHistoryIsARerun()
    {
        IReadOnlyList<TestSession> sessions = FixtureSessions("capture-passed");
        AssembledTest test = Assert.Single(TestRules.Run(sessions).Environments.Single().Tests, t => t.Key == Xp005History.Key(Fqn));
        string environment = TestRules.Run(sessions).Environments.Single().Key;

        Xp005History flaky = new Xp005History().AddKey(test.Key, 376, flaky: 23, window: Window(94, Repeat(6, FlakySample())), environment: environment, target: test.Target);
        Finding finding = One(Inputs(sessions, baselines: flaky));
        Assert.Equal("rerun/passedAloneFlakyOnMain/capture", Verdict(finding));
        Assert.Equal("Passed when re-run alone and flaky on `main` (6.1 %): re-run.", finding.Message);

        Xp005History clean = new Xp005History().AddKey(test.Key, 377, environment: environment, target: test.Target);
        Assert.Equal("orderDependent/passedAlone/capture", Verdict(One(Inputs(sessions, baselines: clean))));
    }

    [Fact]
    public void AFrameworkRetryPassOnACleanTestIsNewlyFlaky()
    {
        TestSession[] sessions = [Job(Trx, 1, 0, Fail(), Pass(AttemptOrigin.FrameworkRetry, 2)), Job(Trx, 1, 5, Fail())];

        Finding newly = One(Inputs(sessions, baselines: new Xp005History().Add(Fqn, 377, environment: Env)));
        Assert.Equal("investigate/newlyFlaky/frameworkRetry", Verdict(newly));
        Assert.Equal("Failed, but passed on a framework retry; it never failed in 377 runs on `main`: this change may have made it flaky.", newly.Message);

        Finding thin = One(Inputs(sessions, baselines: new Xp005History().Add(Fqn, 20, environment: Env)));
        Assert.Equal("rerun/passedOnRerun/frameworkRetry", Verdict(thin));
        Assert.Equal("Failed, but passed on a framework retry: flaky, re-run.", thin.Message);
    }
}
