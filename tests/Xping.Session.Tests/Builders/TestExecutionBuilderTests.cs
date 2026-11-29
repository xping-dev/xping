// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Builders;

public sealed class TestExecutionBuilderTests
{
    private static readonly TestIdentity Identity = new TestIdentityBuilder().WithFullyQualifiedName("A.B").Build();

    [Fact]
    public void AnExecutionDefaultsToTheInitialAttemptAndNothingElse()
    {
        TestExecution execution = new TestExecutionBuilder().WithIdentity(Identity).WithOutcome(TestOutcome.Passed).Build();

        Assert.Equal(Attempt.Initial, execution.Attempt);
        Assert.Null(execution.Duration);
        Assert.Null(execution.StartedAt);
        Assert.Null(execution.Target);
        Assert.Null(execution.TimeoutBudget);
        Assert.Null(execution.Failure);
    }

    [Fact]
    public void AnExecutionWithoutAnIdentityCannotBeBuilt() =>
        Assert.Throws<InvalidOperationException>(() => new TestExecutionBuilder().Build());

    [Theory]
    [InlineData(TestOutcome.Failed)]
    [InlineData(TestOutcome.Timeout)]
    public void AFailureIsKeptOnAFailedOrTimedOutRun(TestOutcome outcome)
    {
        TestExecution execution = new TestExecutionBuilder()
            .WithIdentity(Identity)
            .WithOutcome(outcome)
            .WithException("System.Exception", "boom", "   at A.B()")
            .WithFailureSite(FailureSite.TestSetup)
            .Build();

        Assert.Equal(
            new Failure { ExceptionType = "System.Exception", Message = "boom", StackTrace = "   at A.B()", Site = FailureSite.TestSetup },
            execution.Failure);
    }

    // NUnit records a trace for Assert.Ignore and Assert.Pass; a skipped test is not a failure.
    [Theory]
    [InlineData(TestOutcome.Passed)]
    [InlineData(TestOutcome.Skipped)]
    public void AFailureIsDroppedOnARunThatDidNotFail(TestOutcome outcome) =>
        Assert.Null(new TestExecutionBuilder()
            .WithIdentity(Identity)
            .WithOutcome(outcome)
            .WithException(null, "ignored", "   at NUnit.Framework.Assert.Ignore()")
            .Build()
            .Failure);

    [Fact]
    public void AFailureWithNothingRecordedIsAbsent() =>
        Assert.Null(new TestExecutionBuilder().WithIdentity(Identity).WithOutcome(TestOutcome.Failed).WithException(" ", "", "  ").Build().Failure);

    [Fact]
    public void ATimeRangeSetsTheStartAndTheDuration()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        TestExecution execution = new TestExecutionBuilder().WithIdentity(Identity).WithTimeRange(start, start.AddSeconds(2)).Build();

        Assert.Equal(start, execution.StartedAt);
        Assert.Equal(TimeSpan.FromSeconds(2), execution.Duration);
    }

    [Fact]
    public void ANegativeDurationIsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TestExecutionBuilder().WithDuration(TimeSpan.FromTicks(-1)));

    [Fact]
    public void AttemptsCountFromOne() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TestExecutionBuilder().WithAttempt(0, AttemptOrigin.Initial));

    [Fact]
    public void ARetryRecordsItsOriginAndAttribute() =>
        Assert.Equal(
            new Attempt { Number = 2, Origin = AttemptOrigin.FrameworkRetry, RetryAttribute = "RetryFact" },
            new TestExecutionBuilder().WithIdentity(Identity).WithAttempt(2, AttemptOrigin.FrameworkRetry, "RetryFact").Build().Attempt);
}
