// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.Trx;

/// <summary>Outcomes and failure fields (Spec 021 §6).</summary>
public sealed class TrxOutcomeTests
{
    [Theory]
    [InlineData("Passed", TestOutcome.Passed)]
    [InlineData("PassedButRunAborted", TestOutcome.Passed)]
    [InlineData("Failed", TestOutcome.Failed)]
    [InlineData("Error", TestOutcome.Failed)]
    [InlineData("Timeout", TestOutcome.Timeout)]
    [InlineData("NotExecuted", TestOutcome.Skipped)]
    [InlineData("Inconclusive", TestOutcome.Inconclusive)]
    [InlineData("Warning", TestOutcome.Inconclusive)]
    [InlineData("Completed", TestOutcome.Inconclusive)]
    [InlineData("NotRunnable", TestOutcome.NotExecuted)]
    [InlineData("Aborted", TestOutcome.NotExecuted)]
    [InlineData("Disconnected", TestOutcome.NotExecuted)]
    [InlineData("InProgress", TestOutcome.NotExecuted)]
    [InlineData("Pending", TestOutcome.NotExecuted)]
    [InlineData("LowerCase", TestOutcome.Passed)]
    public async Task EveryTrxOutcomeMapsAsTheTableSays(string test, TestOutcome outcome)
    {
        TestSession session = await TrxSamples.SessionAsync("generic/outcomes.trx");

        Assert.Equal(outcome, Assert.Single(TrxSamples.Named(session, test)).Outcome);
    }

    [Fact]
    public async Task AnUnknownOutcomeIsSkippedWithXPD004()
    {
        ImportResult result = await TrxSamples.ImportAsync("generic/outcomes.trx");

        Assert.Equal(
            ["Result 16 was skipped: its outcome is unknown.", "Result 17 was skipped: its outcome is unknown."],
            result.Diagnostics.Where(d => d.Code == DiagnosticCodes.ExecutionSkipped).Select(d => d.Message));
        Assert.Empty(TrxSamples.Named(result.Sessions[0], "MissingOutcome"));
        Assert.Empty(TrxSamples.Named(result.Sessions[0], "UnknownOutcome"));
    }

    [Fact]
    public async Task NotExecutedIsSkipped()
    {
        TestSession session = await TrxSamples.SessionAsync("vstest-xunit-v3/cart.trx");

        Assert.Equal(TestOutcome.Skipped, Assert.Single(TrxSamples.Named(session, "Acme.Shop.Tests.CartTests.AppliesADiscount")).Outcome);
    }

    [Fact]
    public async Task TimeoutIsTimeout()
    {
        TestSession session = await TrxSamples.SessionAsync("generic/outcomes.trx");

        TestExecution timeout = Assert.Single(TrxSamples.Named(session, "Timeout"));
        Assert.Equal(TestOutcome.Timeout, timeout.Outcome);
        Assert.Equal("Test 'Timeout' timed out after 200ms", timeout.Failure!.Message);
        Assert.Null(timeout.TimeoutBudget);
    }

    [Theory]
    [InlineData("vstest-mstest4/cart.trx")]
    [InlineData("mtp-mstest4/retry-1.trx")]
    public async Task AnMSTestTimeoutIsFailedUnderBothHosts(string report)
    {
        TestSession session = await TrxSamples.SessionAsync(report);

        TestExecution takesTooLong = Assert.Single(TrxSamples.Named(session, "TakesTooLong"));
        Assert.Equal(TestOutcome.Failed, takesTooLong.Outcome);
        Assert.StartsWith("Test 'TakesTooLong' timed out after 200ms", takesTooLong.Failure!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoExceptionTypeIsGuessed()
    {
        foreach (string report in TrxSamples.Reports())
        {
            TestSession session = await TrxSamples.SessionAsync(report);
            Assert.All(session.Executions, e => Assert.Null(e.Failure?.ExceptionType));
            Assert.All(session.Executions, e => Assert.Null(e.Failure?.Site));
        }
    }

    [Fact]
    public async Task AFailureNeedsAMessageOrATrace()
    {
        TestSession session = await TrxSamples.SessionAsync("generic/outcomes.trx");

        Assert.Null(Assert.Single(TrxSamples.Named(session, "BlankErrorInfo")).Failure);

        Failure traceOnly = Assert.Single(TrxSamples.Named(session, "Error")).Failure!;
        Assert.Null(traceOnly.Message);
        Assert.StartsWith("at Acme.Shop.Tests.OutcomeTests.Error()", traceOnly.StackTrace, StringComparison.Ordinal);

        // Trimmed at both ends.
        Assert.EndsWith("line 12", Assert.Single(TrxSamples.Named(session, "Failed")).Failure!.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASkipReasonIsNotAFailure()
    {
        TestSession generic = await TrxSamples.SessionAsync("generic/outcomes.trx");
        TestSession mstest = await TrxSamples.SessionAsync("vstest-mstest4/cart.trx");

        Assert.Null(Assert.Single(TrxSamples.Named(generic, "NotExecuted")).Failure);
        Assert.Null(Assert.Single(TrxSamples.Named(mstest, "AppliesADiscount")).Failure);
    }
}
