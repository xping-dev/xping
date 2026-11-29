// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Session.Models.Builders;

/// <summary>
/// Builds <see cref="TestExecution"/> instances. Optional values stay absent unless set.
/// </summary>
public sealed class TestExecutionBuilder
{
    private TestIdentity? _identity;
    private string? _target;
    private Attempt _attempt = Attempt.Initial;
    private TestOutcome _outcome = TestOutcome.NotExecuted;
    private TimeSpan? _duration;
    private DateTime? _startedAt;
    private TimeoutBudget? _timeoutBudget;
    private string? _exceptionType;
    private string? _message;
    private string? _stackTrace;
    private FailureSite? _site;
    private FailureSignature? _signature;

    /// <summary>Sets which test ran. Required.</summary>
    /// <param name="identity">The identity.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithIdentity(TestIdentity identity)
    {
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        return this;
    }

    /// <summary>Sets the build target of the test binary.</summary>
    /// <param name="target">The target, e.g. <c>net8.0</c>.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithTarget(string? target)
    {
        _target = Present(target);
        return this;
    }

    /// <summary>Sets which run of the test this is. Defaults to <see cref="Attempt.Initial"/>.</summary>
    /// <param name="number">The attempt number, from 1.</param>
    /// <param name="origin">What started the run.</param>
    /// <param name="retryAttribute">The retry attribute's name, when known.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithAttempt(int number, AttemptOrigin origin, string? retryAttribute = null)
    {
        if (number < 1)
            throw new ArgumentOutOfRangeException(nameof(number), number, "Attempts count from 1.");

        _attempt = new Attempt { Number = number, Origin = origin, RetryAttribute = Present(retryAttribute) };
        return this;
    }

    /// <summary>Sets how the run ended. Defaults to <see cref="TestOutcome.NotExecuted"/>.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithOutcome(TestOutcome outcome)
    {
        _outcome = outcome;
        return this;
    }

    /// <summary>Sets how long the run took.</summary>
    /// <param name="duration">The duration. Not negative.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithDuration(TimeSpan? duration)
    {
        if (duration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "A duration cannot be negative.");

        _duration = duration;
        return this;
    }

    /// <summary>Sets when the run started.</summary>
    /// <param name="startedAt">The start time.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithStartedAt(DateTime? startedAt)
    {
        _startedAt = startedAt;
        return this;
    }

    /// <summary>Sets the start time and the duration from a start and an end.</summary>
    /// <param name="startedAt">The start time.</param>
    /// <param name="endedAt">The end time. Not before <paramref name="startedAt"/>.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithTimeRange(DateTime startedAt, DateTime endedAt)
    {
        _startedAt = startedAt;
        return WithDuration(endedAt - startedAt);
    }

    /// <summary>Sets the timeout the test declared.</summary>
    /// <param name="budget">The budget, or <see langword="null"/> when unknown.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithTimeoutBudget(TimeoutBudget? budget)
    {
        _timeoutBudget = budget;
        return this;
    }

    /// <summary>
    /// Sets the exception a failed run reported. Blank values are recorded as absent.
    /// </summary>
    /// <param name="exceptionType">The exception's full type name.</param>
    /// <param name="message">The message.</param>
    /// <param name="stackTrace">The stack trace.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithException(string? exceptionType, string? message, string? stackTrace = null)
    {
        _exceptionType = Present(exceptionType);
        _message = string.IsNullOrEmpty(message) ? null : message;
        _stackTrace = Present(stackTrace) is null ? null : stackTrace;
        return this;
    }

    /// <summary>Sets where in the test lifecycle the run failed.</summary>
    /// <param name="site">The site, or <see langword="null"/> when unknown.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithFailureSite(FailureSite? site)
    {
        _site = site;
        return this;
    }

    /// <summary>Sets the failure signature.</summary>
    /// <param name="signature">The signature, or <see langword="null"/> when there is nothing to sign.</param>
    /// <returns>This builder.</returns>
    public TestExecutionBuilder WithFailureSignature(FailureSignature? signature)
    {
        _signature = signature;
        return this;
    }

    /// <summary>Builds the execution.</summary>
    /// <returns>A new execution.</returns>
    /// <remarks>
    /// A failure is kept only on a failed or timed-out run. NUnit records a trace for
    /// <c>Assert.Ignore</c> too, and a skipped test must not read as a failure.
    /// </remarks>
    public TestExecution Build() => new()
    {
        Identity = _identity ?? throw new InvalidOperationException("An execution needs an identity."),
        Target = _target,
        Attempt = _attempt,
        Outcome = _outcome,
        Duration = _duration,
        StartedAt = _startedAt,
        TimeoutBudget = _timeoutBudget,
        Failure = _outcome.IsFailure() ? BuildFailure() : null,
    };

    private Failure? BuildFailure() =>
        _exceptionType is null && _message is null && _stackTrace is null && _site is null && _signature is null
            ? null
            : new Failure
            {
                ExceptionType = _exceptionType,
                Message = _message,
                StackTrace = _stackTrace,
                Site = _site,
                Signature = _signature,
            };

    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
