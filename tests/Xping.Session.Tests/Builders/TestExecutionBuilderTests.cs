// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Signatures;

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
            new Failure
            {
                ExceptionType = "System.Exception",
                Message = "boom",
                StackTrace = "   at A.B()",
                Site = FailureSite.TestSetup,
                Signature = FailureSignatureBuilder.Build(outcome, "System.Exception", "boom", "   at A.B()", FailureSite.TestSetup),
            },
            execution.Failure);
        Assert.NotNull(execution.Failure!.Signature);
    }

    [Fact]
    public void ASignatureSetByTheProducerIsKeptAsItIs()
    {
        var stored = new FailureSignature
        {
            Version = 1,
            Hash = "0123456789abcdef",
            Dialect = SignatureDialect.Jvm,
            Quality = SignatureQuality.Full,
        };

        TestExecution execution = new TestExecutionBuilder()
            .WithIdentity(Identity)
            .WithOutcome(TestOutcome.Failed)
            .WithException("System.Exception", "boom")
            .WithFailureSignature(stored)
            .Build();

        Assert.Same(stored, execution.Failure!.Signature);
    }

    [Fact]
    public void TheRepositoryRootReachesTheSignature()
    {
        const string trace = "    at Object.<anonymous> (/home/runner/work/shop/shop/packages/cart/src/total.test.js:5:3)";

        FailureSignature? Signed(string? root) => new TestExecutionBuilder()
            .WithIdentity(Identity)
            .WithOutcome(TestOutcome.Failed)
            .WithException("Error", "boom", trace)
            .WithRepositoryRoot(root)
            .Build()
            .Failure!.Signature;

        Assert.Equal(
            FailureSignatureBuilder.Build(TestOutcome.Failed, "Error", "boom", trace, repositoryRoot: "/home/runner/work/shop/shop"),
            Signed("/home/runner/work/shop/shop"));
        Assert.NotEqual(Signed(null), Signed("/home/runner/work/shop/shop"));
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
