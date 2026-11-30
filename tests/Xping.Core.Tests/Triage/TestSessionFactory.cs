// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Triage;
using Xping.Core.Triage.Store;
using Xping.Core.Triage.Windowing;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Store;

namespace Xping.Core.Tests.Triage;

/// <summary>
/// Builds sessions for analysis tests.
/// </summary>
/// <remarks>
/// Everything is explicit and deterministic — fixed timestamps, fixed ids, no clock reads. Analysis
/// is required to produce byte-identical output over unchanged input, so a fixture that varied per
/// run would make that property untestable.
/// </remarks>
internal static class TestSessionFactory
{
    /// <summary>The instant the oldest fixture session starts at.</summary>
    public static readonly DateTime Epoch = new(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>The assembly fixture tests belong to unless told otherwise.</summary>
    public const string DefaultAssembly = "MyApp.Tests";

    /// <summary>
    /// Builds a session id that is stable for a given ordinal.
    /// </summary>
    /// <param name="ordinal">The session's position; 0 is the oldest.</param>
    /// <returns>The id.</returns>
    /// <remarks>
    /// Offset by one so that ordinal zero is not the empty GUID, which the session builder rejects.
    /// </remarks>
    public static Guid SessionIdFor(int ordinal) =>
        new($"00000000-0000-0000-0000-{ordinal + 1:D12}");

    /// <summary>
    /// Builds one execution.
    /// </summary>
    /// <param name="name">Method name; also seeds the fingerprint.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="assembly">Owning assembly.</param>
    /// <param name="durationMs">How long it took.</param>
    /// <param name="attempt">Attempt number; a later attempt is a framework retry.</param>
    /// <param name="retryAttributeName">The retry attribute the producer named, if any.</param>
    /// <param name="errorMessage">Failure text, when the execution failed.</param>
    /// <param name="exceptionType">The type the adapter recorded, when it recorded one.</param>
    /// <param name="stackTrace">The stack trace the adapter recorded, when it recorded one.</param>
    /// <param name="timeoutBudgetMs">
    /// The timeout the test declared for itself, or <see langword="null"/> when it declared none.
    /// </param>
    /// <param name="failureSite">
    /// Where in the lifecycle the failure happened, or <see langword="null"/> when the producer
    /// resolved no site.
    /// </param>
    /// <param name="fingerprint">The fingerprint, when it must not be the name; the key is <c>fp:</c> plus it.</param>
    /// <param name="fullyQualifiedName">The FQN, when it must not derive from the name.</param>
    /// <param name="startOffsetMs">How long after the shared epoch the attempt started.</param>
    /// <returns>The execution.</returns>
    public static TestExecution Execution(
        string name,
        TestOutcome outcome = TestOutcome.Passed,
        string assembly = DefaultAssembly,
        int durationMs = 100,
        int attempt = 1,
        string? retryAttributeName = null,
        string? errorMessage = null,
        string? exceptionType = null,
        string? stackTrace = null,
        int? timeoutBudgetMs = null,
        FailureSite? failureSite = null,
        string? fingerprint = null,
        string? fullyQualifiedName = null,
        int startOffsetMs = 0)
    {
        TestIdentity identity = new TestIdentityBuilder()
            .WithFingerprint(fingerprint ?? name)
            .WithFullyQualifiedName(fullyQualifiedName ?? $"MyApp.Tests.SampleTests.{name}")
            .WithAssembly(assembly)
            .WithDisplayName(name)
            .WithSource("SampleTests.cs", 10)
            .Build();

        TestExecutionBuilder builder = new TestExecutionBuilder()
            .WithIdentity(identity)
            .WithAttempt(attempt, attempt > 1 ? AttemptOrigin.FrameworkRetry : AttemptOrigin.Initial, retryAttributeName)
            .WithOutcome(outcome)
            .WithDuration(TimeSpan.FromMilliseconds(durationMs))
            .WithStartedAt(Epoch.AddMilliseconds(startOffsetMs))
            .WithTimeoutBudget(timeoutBudgetMs is { } budgetMs ? TimeoutBudget.Declared(TimeSpan.FromMilliseconds(budgetMs)) : null)
            .WithFailureSite(failureSite);

        // A caller that named a type or supplied a trace is exercising signature composition and
        // gets exactly what it passed — including a null type, which is what NUnit records for an
        // assertion failure. A caller that passed a message alone gets a plausible type with it,
        // which is what the retry fixtures have always assumed.
        if (exceptionType != null || stackTrace != null)
            builder = builder.WithException(exceptionType, errorMessage, stackTrace);
        else if (errorMessage != null)
            builder = builder.WithException("System.Exception", errorMessage);

        return builder.Build();
    }

    /// <summary>
    /// Builds a session containing the named tests, all passing.
    /// </summary>
    /// <param name="ordinal">The session's position; 0 is the oldest.</param>
    /// <param name="testNames">Tests the session executed.</param>
    /// <returns>The session.</returns>
    public static TestSession Session(int ordinal, params string[] testNames) =>
        Session(ordinal, testNames.Select(n => Execution(n)).ToList());

    /// <summary>
    /// Builds a session containing the given executions.
    /// </summary>
    /// <param name="ordinal">The session's position; 0 is the oldest.</param>
    /// <param name="executions">The executions it recorded.</param>
    /// <param name="sha">Commit it ran at, or <see langword="null"/> for none.</param>
    /// <param name="branch">Branch it ran on, or <see langword="null"/> for none.</param>
    /// <param name="startedAt">Explicit start time; defaults to one minute per ordinal.</param>
    /// <param name="state">Whether the run finished.</param>
    /// <returns>The session.</returns>
    public static TestSession Session(
        int ordinal,
        IReadOnlyList<TestExecution> executions,
        string? sha = null,
        string? branch = null,
        DateTime? startedAt = null,
        TestSessionState state = TestSessionState.Complete)
    {
        DateTime start = startedAt ?? Epoch.AddMinutes(ordinal);

        return new TestSessionBuilder()
            .WithSessionId(SessionIdFor(ordinal))
            .WithStartedAt(start)
            .WithEndedAt(start.AddSeconds(30))
            .WithRun(sha is null && branch is null ? null : new RunContext { Provider = CiProvider.GitHub, CommitSha = sha, Branch = branch })
            .AddExecutions(executions)
            .WithState(state)
            .Build();
    }

    /// <summary>
    /// Returns the session as a producer that saw the run stop early would have recorded it.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <returns>The session, marked partial.</returns>
    public static TestSession Partial(TestSession session) => session with { State = TestSessionState.Partial };

    /// <summary>
    /// Builds a window over the given sessions, ordered as the store would return them.
    /// </summary>
    /// <param name="sessions">The sessions, in any order.</param>
    /// <returns>The window.</returns>
    public static AnalysisWindow Window(params TestSession[] sessions)
    {
        var ordered = sessions
            .OrderByDescending(s => s.StartedAt)
            .ThenBy(s => s.SessionId.ToString("N"), StringComparer.Ordinal)
            .ToList();

        return AnalysisWindow.Create(
            ordered,
            ordered[^1].StartedAt,
            ordered[0].StartedAt,
            WindowResolution.Default,
            null);
    }

    /// <summary>
    /// Builds an analysis context over the given sessions.
    /// </summary>
    /// <param name="sessions">The sessions, in any order.</param>
    /// <returns>The context.</returns>
    public static AnalysisContext Context(params TestSession[] sessions)
    {
        AnalysisWindow window = Window(sessions);

        // Unscoped, as the fixtures are: a context built here stands in for a report the caller did
        // not narrow, so the scope is whatever the newest session turns out to cover.
        string? assembly = window.Sessions.Count == 0
            ? null
            : FirstAssemblyOf(window.Sessions[0]);

        return new AnalysisContext(window, RevisionContext.FromNewest(window.Sessions, assembly));
    }

    /// <summary>
    /// Returns the first assembly a session covers, or <see langword="null"/> when it covers none.
    /// </summary>
    internal static string? FirstAssemblyOf(TestSession session)
    {
        IReadOnlyList<string> assemblies = SessionAssemblies.Of(session);
        return assemblies.Count == 0 ? null : assemblies[0];
    }
}

/// <summary>
/// An in-memory <see cref="ISessionSource"/>.
/// </summary>
/// <remarks>
/// Lets window resolution be tested without a filesystem, which is the point of keeping disk access
/// behind this interface in the first place.
/// </remarks>
internal sealed class FakeSessionSource(params TestSession[] sessions) : ISessionSource
{
    private readonly List<TestSession> _sessions = sessions
        .OrderByDescending(s => s.StartedAt)
        .ThenBy(s => s.SessionId.ToString("N"), StringComparer.Ordinal)
        .ToList();

    /// <summary>Gets or sets a value indicating whether a store was found.</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>Gets the store location.</summary>
    public string? StorePath => "/fake/store";

    /// <summary>Gets or sets the unreadable-file count every read reports.</summary>
    public int UnreadableCount { get; set; }

    /// <summary>
    /// Gets the files every read reports unreadable: the same ones each time, as one store's reads
    /// would meet the same damaged files.
    /// </summary>
    private List<string> UnreadableFiles =>
        [.. Enumerable.Range(0, UnreadableCount).Select(i => $"/fake/store/sessions/unreadable-{i}.json.gz")];

    /// <summary>Gets every bounded read asked of the source, in order.</summary>
    public List<(int MaxSessions, string? Assembly)> Reads { get; } = [];

    /// <summary>Gets the assembly of every one-at-a-time read asked of the source, in order.</summary>
    public List<string?> Scans { get; } = [];

    /// <summary>Gets how many sessions one-at-a-time reads have handed out.</summary>
    public int SessionsRead { get; private set; }

    /// <inheritdoc/>
    /// <remarks>
    /// Narrows rather than selects, exactly as <see cref="LocalSessionSource"/> does. A fake that
    /// merely filtered would let a test assert the behaviour of the fake instead of the behaviour of
    /// the store — and would go on passing after the store stopped doing what it claims.
    /// </remarks>
    public SessionReadResult Read(int maxSessions, string? assembly)
    {
        Reads.Add((maxSessions, assembly));

        IEnumerable<TestSession> matching = assembly == null
            ? _sessions
            : _sessions.Select(s => SessionAssemblies.Project(s, assembly)).OfType<TestSession>();

        return new SessionReadResult([.. matching.Take(maxSessions)], UnreadableFiles);
    }

    /// <inheritdoc/>
    /// <remarks>Unreadable files come last, as files whose name carries no start time do.</remarks>
    public IEnumerable<LocalSessionFile> ReadEach(string? assembly)
    {
        Scans.Add(assembly);

        IEnumerable<TestSession> matching = assembly == null
            ? _sessions
            : _sessions.Select(s => SessionAssemblies.Project(s, assembly)).OfType<TestSession>();

        foreach (TestSession session in matching)
        {
            SessionsRead++;
            yield return new LocalSessionFile(session);
        }

        for (int i = 0; i < UnreadableCount; i++)
            yield return new LocalSessionFile(null);
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> KnownAssemblies() =>
        _sessions
            .SelectMany(SessionAssemblies.Of)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(a => a, StringComparer.Ordinal)
            .ToList();
}
