// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.Session.Models.Builders;

/// <summary>
/// Builds <see cref="TestSession"/> instances. Optional values stay absent unless set: the builder
/// never fills in a time, an environment or a run it wasn't given.
/// </summary>
public sealed class TestSessionBuilder
{
    private readonly List<TestExecution> _executions = [];
    private SessionProducer _producer = SessionProducer.ThisLibrary;
    private Guid _sessionId = Guid.NewGuid();
    private DateTime? _startedAt;
    private DateTime? _endedAt;
    private TestSessionState _state = TestSessionState.Complete;
    private RunContext? _run;
    private SessionEnvironment? _environment;

    /// <summary>Sets what wrote the session. Defaults to <see cref="SessionProducer.ThisLibrary"/>.</summary>
    /// <param name="producer">The producer.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder WithProducer(SessionProducer producer)
    {
        _producer = producer ?? throw new ArgumentNullException(nameof(producer));
        return this;
    }

    /// <summary>Sets the session id. Defaults to a new one.</summary>
    /// <param name="sessionId">The id. Not empty.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder WithSessionId(Guid sessionId)
    {
        if (sessionId == Guid.Empty)
            throw new ArgumentException("Session ID cannot be empty.", nameof(sessionId));

        _sessionId = sessionId;
        return this;
    }

    /// <summary>Sets when the run started.</summary>
    /// <param name="startedAt">The start time, or <see langword="null"/> when unknown.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder WithStartedAt(DateTime? startedAt)
    {
        _startedAt = startedAt;
        return this;
    }

    /// <summary>Sets when the run ended.</summary>
    /// <param name="endedAt">The end time, or <see langword="null"/> when unknown.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder WithEndedAt(DateTime? endedAt)
    {
        _endedAt = endedAt;
        return this;
    }

    /// <summary>Sets whether the run finished. Defaults to <see cref="TestSessionState.Complete"/>.</summary>
    /// <param name="state">The state.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder WithState(TestSessionState state)
    {
        _state = state;
        return this;
    }

    /// <summary>Sets where the session came from in CI.</summary>
    /// <param name="run">The run, or <see langword="null"/> for a local run.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder WithRun(RunContext? run)
    {
        _run = run;
        return this;
    }

    /// <summary>Sets the environment.</summary>
    /// <param name="environment">The environment, or <see langword="null"/> when unknown.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder WithEnvironment(SessionEnvironment? environment)
    {
        _environment = environment;
        return this;
    }

    /// <summary>Adds an execution.</summary>
    /// <param name="execution">The execution.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder AddExecution(TestExecution execution)
    {
        _executions.Add(execution ?? throw new ArgumentNullException(nameof(execution)));
        return this;
    }

    /// <summary>Adds executions, in order.</summary>
    /// <param name="executions">The executions.</param>
    /// <returns>This builder.</returns>
    public TestSessionBuilder AddExecutions(IEnumerable<TestExecution> executions)
    {
        foreach (TestExecution execution in executions ?? throw new ArgumentNullException(nameof(executions)))
            AddExecution(execution);

        return this;
    }

    /// <summary>
    /// Gets what the last <see cref="Build"/> demoted or marked indistinct (Spec 002 §7), one note
    /// per method. Empty before the first build.
    /// </summary>
    public IReadOnlyList<IdentityNote> IdentityNotes { get; private set; } = [];

    /// <summary>
    /// Builds the session. Runs the run-level case resolution (Spec 002 §7) over the executions
    /// first: a method with an unsafe or colliding case loses its case IDs, and executions sharing a
    /// key nothing can split are marked indistinct. <see cref="IdentityNotes"/> says which.
    /// </summary>
    /// <returns>A new session holding a resolved copy of the executions added so far.</returns>
    public TestSession Build()
    {
        (TestExecution[] executions, IReadOnlyList<IdentityNote> notes) = CaseResolution.Resolve(_executions);
        IdentityNotes = notes;

        return new()
        {
            Producer = _producer,
            SessionId = _sessionId,
            StartedAt = _startedAt,
            EndedAt = _endedAt,
            State = _state,
            Run = _run,
            Environment = _environment,
            Executions = executions,
        };
    }
}
