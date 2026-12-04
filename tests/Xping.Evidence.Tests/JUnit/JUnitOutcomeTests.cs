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
        TestSession logger = await JUnitSamples.SessionAsync("junitxml-logger/mstest4.xml");
        TestSession console = await JUnitSamples.SessionAsync("xunit/v2-console.xml");

        Assert.Null(Assert.Single(JUnitSamples.Named(gitlab, "rejects an empty order")).Failure!.ExceptionType);
        Assert.Null(Assert.Single(JUnitSamples.Named(gitlab, "panics")).Failure!.ExceptionType);
        Assert.All(logger.Executions.Where(e => e.Failure is not null), e => Assert.Null(e.Failure!.ExceptionType));
        Assert.Equal(
            "System.InvalidOperationException",
            Assert.Single(JUnitSamples.Named(console, "Acme.Shop.Tests.CartTests.ThrowsUnexpectedly")).Failure!.ExceptionType);
    }

    [Fact]
    public async Task GosFailedMessageIsReplacedByThePanicValue()
    {
        TestSession session = await JUnitSamples.SessionAsync("gotestsum/shop.xml");

        Failure failure = Assert.Single(JUnitSamples.Named(session, "TestPlaceWithoutACart")).Failure!;
        Assert.Null(failure.ExceptionType);
        Assert.Equal("runtime error: invalid memory address or nil pointer dereference", failure.Message);
        Assert.StartsWith("=== RUN   TestPlaceWithoutACart", failure.StackTrace, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("gotestsum/shop.xml")]
    [InlineData("go-junit-report/shop.xml")]
    public async Task GosFailedMessageIsReplacedByTheTestsLogOutput(string report)
    {
        TestSession session = await JUnitSamples.SessionAsync(report);

        Assert.Equal("Total() = 41, want 42", Assert.Single(JUnitSamples.Named(session, "TestTotalIncludesTax")).Failure!.Message);
        Assert.Equal(
            "Error Trace:\t/home/runner/work/acme/acme/cart/cart_test.go:28\nError:      \tNot equal:\nexpected: 42\nactual  : 41\nTest:       \tTestTotalWithTestify",
            Assert.Single(JUnitSamples.Named(session, "TestTotalWithTestify")).Failure!.Message);
    }

    [Theory]
    [InlineData("gotestsum/shop.xml", "TestPricedItem")]
    [InlineData("go-junit-report/shop.xml", "TestPricedItem")]
    [InlineData("go-junit-report/shop.xml", "TestPlaceWithoutACart")]
    public async Task AGoFailureWithNothingButFailedHasNoMessageAndNoSignature(string report, string test)
    {
        TestSession session = await JUnitSamples.SessionAsync(report);

        // go-junit-report's text is empty too, so no failure is recorded at all.
        Failure? failure = Assert.Single(JUnitSamples.Named(session, test)).Failure;
        Assert.Null(failure?.Message);
        Assert.Null(failure?.Signature);
    }

    [Fact]
    public async Task FailedIsKeptWhenTheWriterGaveAType()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".xml");
        await File.WriteAllTextAsync(
            path,
            """<testsuite name="s"><testcase classname="c" name="t"><failure type="AssertionError" message="Failed">cart_test.go:22: boom</failure></testcase></testsuite>""",
            TestContext.Current.CancellationToken);
        try
        {
            ImportResult result = await JUnitSamples.Importer.ImportAsync(path, JUnitSamples.Context(), CancellationToken.None);

            Assert.Equal("Failed", Assert.Single(Assert.Single(result.Sessions).Executions).Failure!.Message);
        }
        finally
        {
            File.Delete(path);
        }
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
        TestSession session = await JUnitSamples.SessionAsync("pytest/rerunfailures.xml");

        // After the call failure, the teardown testcase is the same run and adds nothing.
        IReadOnlyList<TestExecution> fails = JUnitSamples.Named(session, "test_fails_then_errors_in_teardown");
        Assert.Equal(3, fails.Count);
        Assert.StartsWith("AssertionError: assert 'db' == 'other'", fails[2].Failure!.Message, StringComparison.Ordinal);

        // After runs with no failure, it is a run of its own.
        IReadOnlyList<TestExecution> passes = JUnitSamples.Named(session, "test_passes_then_errors_in_teardown");
        Assert.Equal(3, passes.Count);
        Assert.StartsWith("failed on teardown with ", passes[2].Failure!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PytestSetupAndTeardownErrorsSetTheSite()
    {
        TestSession session = await JUnitSamples.SessionAsync("pytest/rerunfailures.xml");

        Assert.Equal(FailureSite.TestSetup, JUnitSamples.Named(session, "test_errors_in_setup")[^1].Failure!.Site);
        Assert.Equal(FailureSite.TestTeardown, JUnitSamples.Named(session, "test_passes_then_errors_in_teardown")[^1].Failure!.Site);

        // A failure in the call states no site.
        Assert.Null(JUnitSamples.Named(session, "test_total")[^1].Failure!.Site);
    }

    [Fact]
    public async Task NoOtherWriterStatesASite()
    {
        foreach (string report in new[] { "surefire/cart.xml", "gradle/cart.xml", "jest-junit/retry.xml", "generic/gitlab.xml" })
        {
            TestSession session = await JUnitSamples.SessionAsync(report);
            Assert.All(session.Executions, e => Assert.Null(e.Failure?.Site));
        }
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
