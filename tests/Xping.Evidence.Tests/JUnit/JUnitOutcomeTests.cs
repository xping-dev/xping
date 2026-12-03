// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>Outcomes and failures (Spec 020 §6).</summary>
public sealed class JUnitOutcomeTests
{
    [Fact]
    public async Task ErrorAndFailureBothMeanFailed()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        TestExecution error = Assert.Single(JUnitSamples.Named(session, "panics"));
        TestExecution failure = Assert.Single(JUnitSamples.Named(session, "rejects an empty order"));
        Assert.Equal(TestOutcome.Failed, error.Outcome);
        Assert.Equal(TestOutcome.Failed, failure.Outcome);
        Assert.Equal("panic: boom", error.Failure!.Message);
        Assert.StartsWith("goroutine 1 [running]:", error.Failure.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailureOutranksASkip()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        Assert.Equal(TestOutcome.Failed, Assert.Single(JUnitSamples.Named(session, "fails and skips")).Outcome);
        Assert.Equal(TestOutcome.Skipped, Assert.Single(JUnitSamples.Named(session, "is skipped")).Outcome);
        Assert.Equal(TestOutcome.Passed, Assert.Single(JUnitSamples.Named(session, "creates an order")).Outcome);
    }

    [Fact]
    public async Task ATypeThatOnlyNamesTheElementIsNoExceptionType()
    {
        TestSession gitlab = await JUnitSamples.SessionAsync("generic/gitlab.xml");
        TestSession logger = await JUnitSamples.SessionAsync("junitxml-logger/mstest-4.xml");
        TestSession console = await JUnitSamples.SessionAsync("xunit/v2-console.xml");

        Assert.Null(Assert.Single(JUnitSamples.Named(gitlab, "rejects an empty order")).Failure!.ExceptionType);
        Assert.Null(Assert.Single(JUnitSamples.Named(gitlab, "panics")).Failure!.ExceptionType);
        Assert.All(logger.Executions.Where(e => e.Failure is not null), e => Assert.Null(e.Failure!.ExceptionType));
        Assert.Equal(
            "System.InvalidOperationException",
            Assert.Single(JUnitSamples.Named(console, "Acme.Shop.Tests.CartTests.ThrowsUnexpectedly")).Failure!.ExceptionType);
    }

    [Fact]
    public async Task OnlyTheFirstFailureIsRead()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        Failure failure = Assert.Single(JUnitSamples.Named(session, "fails and skips")).Failure!;
        Assert.Equal(("AssertionError", "first", "trace one"), (failure.ExceptionType, failure.Message, failure.StackTrace));
    }

    [Fact]
    public async Task TheTraceIsTrimmedAndKeptRaw()
    {
        TestSession session = await JUnitSamples.SessionAsync("xunit/v3-retry-1.xml");

        string trace = Assert.Single(JUnitSamples.Named(session, "Acme.Shop.Tests.CartTests.TotalIsWrong")).Failure!.StackTrace!;
        Assert.StartsWith("at Acme.Shop.Tests.CartTests.TotalIsWrong()", trace, StringComparison.Ordinal);
        Assert.EndsWith("BindingFlags invokeAttr)", trace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PytestsTeardownTestcaseIsNotARetry()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/pytest-teardown.xml");

        // The call failure explains the run; the teardown testcase that follows it adds nothing.
        TestExecution total = Assert.Single(JUnitSamples.Named(session, "test_total"));
        Assert.Equal("assert 2 == 3", total.Failure!.Message);

        // Alone in its group, a teardown error is the run.
        TestExecution close = Assert.Single(JUnitSamples.Named(session, "test_close"));
        Assert.Equal(TestOutcome.Failed, close.Outcome);
        Assert.Equal(1, close.Attempt.Number);
    }

    [Fact]
    public async Task NoTimeoutIsInferred()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        TestExecution timedOut = JUnitSamples.Named(session, "retries the payment")[0];
        Assert.Equal("payment timed out", timedOut.Failure!.Message);
        Assert.Equal(TestOutcome.Failed, timedOut.Outcome);
        Assert.All(session.Executions, e => Assert.NotEqual(TestOutcome.Timeout, e.Outcome));
        Assert.All(session.Executions, e => Assert.Null(e.TimeoutBudget));
    }
}
