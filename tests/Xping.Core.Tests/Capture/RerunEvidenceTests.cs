// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Capture;
using Xping.Core.Rerun;
using Xping.Core.Tests.Rules;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Capture;

public sealed class RerunEvidenceTests
{
    private const string Key = "fqn:" + Fqn;

    private static readonly DateTime Start = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    private static FailedTest Selected(TestExecution failure) =>
        Assert.Single(RerunSelection.FailedTests(TestRules.Run(Initial(failure))));

    private static RerunInvocation Invocation(params string[] keys) => new(["run"], "/r/1", RerunScope.Test, keys, CmdSafe: true);

    private static InvocationResult Ran(RerunInvocation invocation, params TestExecution[] executions) =>
        new(invocation, CaptureInvocationState.Ran, [Job(TrxProducer, 1, 5, executions)]);

    private const string TrxProducer = Trx;

    private static AttemptEvidence Of(FailedTest test, params InvocationResult[] invocations) =>
        RerunEvidence.Of([test], invocations, new Dictionary<FailedTest, int>());

    [Fact]
    public void TheFirstInvocationThatRanATestWins()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed));

        AttemptEvidence evidence = Of(
            test,
            Ran(Invocation(Key), Exec(TestOutcome.Passed)),
            Ran(Invocation(Key), Exec(TestOutcome.Failed)));

        Assert.Equal(TestOutcome.Passed, Assert.Single(Assert.Single(evidence.Found).Executions).Outcome);
    }

    [Fact]
    public void ATestOutsideTheInvocationsKeysIsDropped()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed));

        AttemptEvidence evidence = Of(test, Ran(Invocation("fqn:Other.Key"), Exec(TestOutcome.Passed)));

        Assert.Empty(evidence.Found);
        Assert.Equal(CaptureNotReRunReason.NoResult, Assert.Single(evidence.Missing).Reason);
    }

    [Fact]
    public void UnselectedCasesAreDropped()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed));

        AttemptEvidence evidence = Of(
            test, Ran(Invocation(Key), Exec(TestOutcome.Passed), Exec(TestOutcome.Failed, fqn: Fqn + "Twin")));

        Assert.Single(Assert.Single(evidence.Found).Executions);
    }

    [Fact]
    public void KeyAloneMatchesWhenTheFirstRunHadNoTarget()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed, target: null, assembly: null));

        AttemptEvidence evidence = Of(test, Ran(Invocation(Key), Exec(TestOutcome.Passed, target: "net8.0")));

        Assert.Single(evidence.Found);
    }

    [Fact]
    public void TwoMatchesAreAmbiguous()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed, target: null, assembly: null));

        AttemptEvidence evidence = Of(
            test, Ran(Invocation(Key), Exec(TestOutcome.Passed, target: "net8.0"), Exec(TestOutcome.Passed, target: "net10.0")));

        Assert.Empty(evidence.Found);
        Assert.Equal(CaptureNotReRunReason.Ambiguous, Assert.Single(evidence.Missing).Reason);
    }

    [Fact]
    public void ATrxAndAJUnitReportOfOneReRunAreOneAttempt()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed, target: null));
        InvocationResult both = new(Invocation(Key), CaptureInvocationState.Ran,
        [
            Job(Trx, 1, 5, Exec(TestOutcome.Passed, target: "net8.0")) with { SessionId = Guid.NewGuid() },
            Job(SessionProducer.ImportJunit, 1, 5, Exec(TestOutcome.Passed, target: null, assembly: null)) with { SessionId = Guid.NewGuid() },
        ]);

        AttemptEvidence evidence = Of(test, both);

        Assert.Empty(evidence.Missing);
        TestExecution written = Assert.Single(Assert.Single(evidence.Found).Executions);
        Assert.Equal(TestOutcome.Passed, written.Outcome);
    }

    [Fact]
    public void NoMatchIsNoResult()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed));

        AttemptEvidence evidence = Of(test, Ran(Invocation(Key)));

        Assert.Equal(CaptureNotReRunReason.NoResult, Assert.Single(evidence.Missing).Reason);
    }

    [Fact]
    public void AnInvocationThatDidNotRunSaysWhy()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed));

        foreach ((CaptureInvocationState state, CaptureNotReRunReason reason) in new[]
        {
            (CaptureInvocationState.TimedOut, CaptureNotReRunReason.TimeCap),
            (CaptureInvocationState.Cancelled, CaptureNotReRunReason.Cancelled),
            (CaptureInvocationState.NotCmdSafe, CaptureNotReRunReason.NotCmdSafe),
            (CaptureInvocationState.NotStarted, CaptureNotReRunReason.NotStarted),
        })
        {
            AttemptEvidence evidence = Of(test, new InvocationResult(Invocation(Key), state, []));
            Assert.Equal(reason, Assert.Single(evidence.Missing).Reason);
        }
    }

    [Fact]
    public void RetriesInsideAReRunAreKeptInOrder()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed));

        AttemptEvidence evidence = Of(
            test,
            Ran(Invocation(Key), Exec(TestOutcome.Passed, AttemptOrigin.FrameworkRetry, 2), Exec(TestOutcome.Failed)));

        Assert.Equal(
            [(TestOutcome.Failed, 2), (TestOutcome.Passed, 3)],
            Assert.Single(evidence.Found).Executions.Select(e => (e.Outcome, e.Attempt.Number)));
    }

    [Fact]
    public void ReRunExecutionsKeepTheFirstRunsIdentityAndTarget()
    {
        TestExecution failure = Exec(TestOutcome.Failed, target: null, assembly: null, file: "tests/CartTests.cs");
        FailedTest test = Selected(failure);
        TestExecution rerun = Exec(TestOutcome.Passed, target: "net8.0") with { Duration = TimeSpan.FromSeconds(3) };

        TestExecution written = Assert.Single(Assert.Single(Of(test, Ran(Invocation(Key), rerun)).Found).Executions);

        Assert.Equal(test.Failure.Identity, written.Identity);
        Assert.Null(written.Target);
        Assert.Equal(TimeSpan.FromSeconds(3), written.Duration);
        Assert.Equal(new Attempt { Number = 2, Origin = AttemptOrigin.XpingRerun }, written.Attempt);
    }

    [Fact]
    public void AttemptNumbersFollowTheFirstRunsHighest()
    {
        FailedTest test = Assert.Single(RerunSelection.FailedTests(TestRules.Run(Initial(
            Exec(TestOutcome.Failed), Exec(TestOutcome.Failed, AttemptOrigin.FrameworkRetry, 2)))));
        Dictionary<FailedTest, int> highest = [];

        AttemptEvidence first = RerunEvidence.Of([test], [Ran(Invocation(Key), Exec(TestOutcome.Failed), Exec(TestOutcome.Passed, AttemptOrigin.FrameworkRetry, 2))], highest);
        AttemptEvidence second = RerunEvidence.Of([test], [Ran(Invocation(Key), Exec(TestOutcome.Passed))], highest);

        Assert.Equal([3, 4], Assert.Single(first.Found).Executions.Select(e => e.Attempt.Number));
        Assert.Equal([5], Assert.Single(second.Found).Executions.Select(e => e.Attempt.Number));
    }

    [Fact]
    public void ASessionIsPartialWhenAnInvocationWasCut()
    {
        FailedTest test = Selected(Exec(TestOutcome.Failed));
        AttemptEvidence evidence = Of(
            test,
            Ran(Invocation(Key), Exec(TestOutcome.Passed)),
            new InvocationResult(Invocation("fqn:Other.Key"), CaptureInvocationState.TimedOut, []));

        TestSession session = Assert.Single(CaptureAttemptSession.Build(evidence, "1.0.0", Guid.NewGuid, Start, Start.AddSeconds(5), null));

        Assert.True(evidence.Partial);
        Assert.Equal(TestSessionState.Partial, session.State);
    }

    [Fact]
    public void ReRunsFollowTheirFirstRunsEnvironment()
    {
        TestSession linux = Job(SessionProducer.SdkDotnet, 1, 0, "linux-x64/test", Exec(TestOutcome.Failed));
        TestSession windows = Job(SessionProducer.SdkDotnet, 1, 0, "windows-x64/test", Exec(TestOutcome.Failed, fqn: Fqn + "Win"));
        IReadOnlyList<FailedTest> failed = RerunSelection.FailedTests(TestRules.Run(linux, windows));
        RunContext run = new() { Provider = CiProvider.GitHub, RunId = "100", RunAttempt = 1 };

        AttemptEvidence evidence = RerunEvidence.Of(
            failed,
            [Ran(Invocation(Key, Key + "Win"), Exec(TestOutcome.Passed), Exec(TestOutcome.Passed, fqn: Fqn + "Win"))],
            new Dictionary<FailedTest, int>());
        IReadOnlyList<TestSession> sessions = CaptureAttemptSession.Build(evidence, "1.0.0", Guid.NewGuid, Start, Start, run);

        Assert.Equal(["linux-x64/test", "windows-x64/test"], sessions.Select(s => s.Environment!.Key));
        Assert.All(sessions, s => Assert.Equal(CaptureAttemptSession.ProducerName, s.Producer.Name));
        Assert.All(sessions, s => Assert.Same(run, s.Run));
    }
}
