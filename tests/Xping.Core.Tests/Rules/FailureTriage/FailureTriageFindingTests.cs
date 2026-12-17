// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>The finding (Spec 032 §9) and its texts (§10).</summary>
public sealed class FailureTriageFindingTests
{
    [Fact]
    public void TheSubjectIsTheFailureAttempt()
    {
        TestExecution failure = Exec(TestOutcome.Failed, AttemptOrigin.FrameworkRetry, 2, fqn: "Shop.Tests.BaseTests.Adds", concreteClass: "Shop.Tests.CartTests");

        Finding finding = One(Initial(
            Exec(TestOutcome.Passed, fqn: "Shop.Tests.BaseTests.Adds", concreteClass: "Shop.Tests.CartTests"),
            failure));

        TestSubject subject = Assert.IsType<TestSubject>(finding.Subject);
        Assert.Equal(TestSubject.From(failure), subject);
        Assert.Equal("Shop.Tests.CartTests.Adds", subject.Name);
        Assert.Equal(SubjectOrigin.Results, subject.Origin);
        Assert.Equal(FindingIds.ForExecution(RuleIds.FailureTriage, failure.Identity.Key, Env + "\nnet8.0"), finding.Id);
    }

    [Fact]
    public void FindingsAreHighConfidenceWithoutACeiling()
    {
        Finding finding = One(Initial(Fail()));

        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
        Assert.Null(finding.HistoryConfidence);
    }

    [Fact]
    public void EvidenceIsInTheDocumentedOrder()
    {
        TestSession[] sessions =
        [
            Job(Trx, 1, 0, Fail()),
            Job(Trx, 2, 10, Fail(), Fail(AttemptOrigin.FrameworkRetry, 2)),
            Job(CaptureProducer, 2, 15, Fail(AttemptOrigin.XpingRerun, 3)),
        ];

        Finding finding = One(Inputs(sessions, [Change(TestChangeKind.Modified)], []));

        Assert.Equal(["testFailed", "rerunAttempts", "rerunAttempts", "rerunAttempts", "changeLink", "triageVerdict"], Kinds(finding));
        Assert.Equal(
            [EvidenceSource.Results, EvidenceSource.Attempts, EvidenceSource.Attempts, EvidenceSource.Attempts, EvidenceSource.Diff, EvidenceSource.Verdict],
            finding.Evidence.Select(e => e.Source));
        Assert.True(Item(finding, "triageVerdict").Data["linked"].BooleanValue);
    }

    [Fact]
    public void TestFailedHoldsSignatureFieldsOnly()
    {
        Failure failure = new()
        {
            ExceptionType = "System.Exception",
            Site = FailureSite.TestBody,
            Signature = Signature("aaaabbbbccccdddd", "System.InvalidOperationException", FailureSite.FixtureSetup) with { Quality = SignatureQuality.Degraded },
        };

        Evidence item = Item(One(Initial(Exec(TestOutcome.Failed, failure: failure))), "testFailed");

        Assert.Equal(
            ["attempt", "exceptionType", "outcome", "runAttempt", "signature", "signatureQuality", "site"],
            item.Data.Keys);
        Assert.Equal("System.InvalidOperationException", item.Data["exceptionType"].TextValue);
        Assert.Equal("fixtureSetup", item.Data["site"].TextValue);
        Assert.Equal("aaaabbbbccccdddd", item.Data["signature"].TextValue);
        Assert.Equal("degraded", item.Data["signatureQuality"].TextValue);
        Assert.Equal("failed", item.Data["outcome"].TextValue);
        Assert.Equal("Failed with `System.InvalidOperationException` in fixture setup.", item.Text);
    }

    [Fact]
    public void TestFailedFallsBackToTheFailuresOwnFields()
    {
        Evidence item = Item(
            One(Job(Trx, null, 0, Exec(TestOutcome.Failed, failure: new Failure { ExceptionType = "System.IO.IOException", Site = FailureSite.TestTeardown }))),
            "testFailed");

        Assert.Equal(["attempt", "exceptionType", "outcome", "site"], item.Data.Keys);
        Assert.Equal("Failed with `System.IO.IOException` in teardown.", item.Text);
    }

    [Theory]
    [InlineData(TestOutcome.Failed, null, null, "Failed.")]
    [InlineData(TestOutcome.Failed, null, FailureSite.TestBody, "Failed.")]
    [InlineData(TestOutcome.Failed, null, FailureSite.TestSetup, "Failed in setup.")]
    [InlineData(TestOutcome.Failed, "System.InvalidOperationException", FailureSite.TestSetup, "Failed with `System.InvalidOperationException` in setup.")]
    [InlineData(TestOutcome.Failed, "E", FailureSite.FixtureTeardown, "Failed with `E` in fixture teardown.")]
    [InlineData(TestOutcome.Failed, "E", FailureSite.AssemblySetup, "Failed with `E` in assembly setup.")]
    [InlineData(TestOutcome.Failed, "E", FailureSite.AssemblyTeardown, "Failed with `E` in assembly teardown.")]
    [InlineData(TestOutcome.Timeout, "System.TimeoutException", null, "Timed out.")]
    [InlineData(TestOutcome.Timeout, "System.TimeoutException", FailureSite.TestSetup, "Timed out in setup.")]
    public void TestFailedTextsNameTheTypeAndSite(TestOutcome outcome, string? exceptionType, FailureSite? site, string text) =>
        Assert.Equal(
            text,
            Item(One(Initial(Exec(outcome, failure: new Failure { ExceptionType = exceptionType, Site = site }))), "testFailed").Text);

    [Fact]
    public void MessagesMatchTheExamples()
    {
        Assert.Equal(
            "Failed all 3 runs on this commit, the same way: investigate.",
            One(Initial(Fail()), CaptureRerun(5, Fail(AttemptOrigin.XpingRerun, 2)), CaptureRerun(6, Fail(AttemptOrigin.XpingRerun, 3))).Message);
        Assert.Equal(
            "Passed when re-run alone: flaky, or depends on test order or shared state.",
            One(Initial(Fail()), CaptureRerun(5, Pass(AttemptOrigin.XpingRerun, 2))).Message);

        RuleInputs nothing = Inputs([Initial(Fail())]) with { Baselines = new NoBaselines("main") };
        Assert.Equal(
            "Not enough evidence: no re-run on this commit, and no history on `main`; run the tests through `xping capture`.",
            Assert.Single(RuleHarness.Evaluate(Rule, nothing)).Message);
    }

    [Fact]
    public void NoTextQuotesAFailureMessage()
    {
        const string Token = "planted-secret-7f3a";
        Failure failure = new() { ExceptionType = "System.Exception", Message = Token, StackTrace = "at " + Token + "()" };

        IReadOnlyList<Finding> findings = Run(
            Initial(Exec(TestOutcome.Failed, failure: failure), Exec(TestOutcome.Failed, AttemptOrigin.FrameworkRetry, 2, failure: failure)),
            CaptureRerun(5, Exec(TestOutcome.Failed, AttemptOrigin.XpingRerun, 3, failure: failure)));

        Finding finding = Assert.Single(findings);
        Assert.DoesNotContain(Token, finding.Message, StringComparison.Ordinal);
        Assert.All(finding.Evidence, e =>
        {
            Assert.DoesNotContain(Token, e.Text, StringComparison.Ordinal);
            Assert.All(e.Data.Values, v => Assert.DoesNotContain(Token, v.ToString(), StringComparison.Ordinal));
        });
    }

    [Fact]
    public void LocalAndCiFindingsDifferInId()
    {
        Finding ci = One(Job(Trx, 1, 0, Env, Fail()));
        Finding local = One(Job(Trx, null, 0, "local/macos-arm64", Fail()));

        Assert.NotEqual(ci.Id, local.Id);
        Assert.Equal(ci.Subject, local.Subject);
    }

    [Fact]
    public void ALongBranchNameIsCutToOneSentence()
    {
        RuleInputs inputs = Inputs([Initial(Fail())]) with { Baselines = new NoBaselines(new string('b', 200)) };

        Finding finding = Assert.Single(RuleHarness.Evaluate(Rule, inputs));

        Assert.True(finding.Message.Length <= FindingText.MaxSentenceLength);
        Assert.StartsWith("Not enough evidence: no re-run on this commit, and no history on `", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASessionWithoutAnEnvironmentUsesTheEmptyKey()
    {
        Finding finding = One(Job(Trx, 1, 0, environment: null, Exec(TestOutcome.Failed, target: null)));

        Assert.Null(finding.Discriminator);
    }

    private sealed class NoBaselines(string branch) : IBaselineSource
    {
        public string Branch => branch;

        public TestBaseline? Find(string testKey, string environmentKey, string? target) => null;

        public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys) => [];
    }
}
