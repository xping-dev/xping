// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Triage.Model;
using Xping.Core.Triage.Windowing;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Triage.Indexes;

/// <summary>
/// One execution, together with the session it belongs to.
/// </summary>
/// <param name="Session">The session the execution ran in.</param>
/// <param name="SessionIndex">Position of that session in the window; 0 is the newest.</param>
/// <param name="Position">
/// The execution's index in its session. Executions carry no id, so this, with the session id, is
/// what tells two of them apart and breaks ordering ties.
/// </param>
/// <param name="Execution">The execution itself.</param>
internal sealed record ExecutionRef(TestSession Session, int SessionIndex, int Position, TestExecution Execution)
{
    /// <summary>Gets a value indicating whether this execution failed.</summary>
    public bool Failed => Execution.Outcome.IsFailure();

    /// <summary>
    /// Gets a value indicating whether this execution ran to a verdict — passed, failed or timed out.
    /// </summary>
    /// <remarks>
    /// A skipped, inconclusive or unexecuted test recorded that it was there, and nothing about
    /// whether it works. Any question of the form "did it pass before" has to be asked only of the
    /// executions that could have answered it, or a test skipped nineteen times and failed once
    /// reads as one that passed nineteen times.
    /// </remarks>
    public bool HasVerdict => Execution.Outcome is TestOutcome.Passed or TestOutcome.Failed or TestOutcome.Timeout;

    /// <summary>Gets how long the execution took in whole milliseconds, or <see langword="null"/> when it recorded no duration.</summary>
    public long? DurationMs => Execution.Duration is { } duration ? (long)duration.TotalMilliseconds : null;
}

/// <summary>
/// Everything derived from the window that more than one provider needs.
/// </summary>
/// <remarks>
/// <para>
/// Built once and shared. Providers are forbidden from calling each other, so without a shared index
/// each would rebuild the same fingerprint-to-executions map — the work would multiply by the number
/// of providers, and worse, two providers could disagree about what "this test's executions" means.
/// </para>
/// <para>
/// Every enumeration this exposes is ordered. Dictionaries back the lookups, but their enumeration
/// order is not stable across processes, and the report has to be byte-identical between runs.
/// </para>
/// </remarks>
internal sealed class TestIndex
{
    private readonly Dictionary<string, List<ExecutionRef>> _byFingerprint;
    private readonly Dictionary<string, List<ExecutionRef>> _runsByFingerprint;
    private readonly Dictionary<string, List<ExecutionRef>> _verdictRunsByFingerprint;
    private readonly Dictionary<string, int> _sessionsRunIn;
    private readonly Dictionary<string, TestReference> _references;
    private readonly Dictionary<Guid, int> _sessionPositions;

    private TestIndex(
        AnalysisWindow window,
        Dictionary<string, List<ExecutionRef>> byFingerprint,
        Dictionary<string, List<ExecutionRef>> runsByFingerprint,
        Dictionary<string, List<ExecutionRef>> verdictRunsByFingerprint,
        Dictionary<string, int> sessionsRunIn,
        Dictionary<string, TestReference> references,
        Dictionary<Guid, int> sessionPositions,
        IReadOnlyList<string> fingerprints)
    {
        Window = window;
        _byFingerprint = byFingerprint;
        _runsByFingerprint = runsByFingerprint;
        _verdictRunsByFingerprint = verdictRunsByFingerprint;
        _sessionsRunIn = sessionsRunIn;
        _references = references;
        _sessionPositions = sessionPositions;
        Fingerprints = fingerprints;
    }

    /// <summary>Gets the window this index was built over.</summary>
    public AnalysisWindow Window { get; }

    /// <summary>
    /// Gets every test fingerprint in the window, in ordinal order.
    /// </summary>
    /// <remarks>
    /// Sorted rather than insertion-ordered so that a provider iterating tests emits findings in the
    /// same sequence on every run, whatever order the sessions happened to be read in.
    /// </remarks>
    public IReadOnlyList<string> Fingerprints { get; }

    /// <summary>
    /// Gets the executions of one test, newest session first.
    /// </summary>
    /// <param name="fingerprint">The test to look up.</param>
    /// <returns>Its executions, or an empty list when the test is not in the window.</returns>
    public IReadOnlyList<ExecutionRef> ExecutionsOf(string fingerprint) =>
        _byFingerprint.TryGetValue(fingerprint, out List<ExecutionRef>? executions) ? executions : [];

    /// <summary>
    /// Gets the runs of one test, newest session first — one entry per session.
    /// </summary>
    /// <param name="fingerprint">The test to look up.</param>
    /// <returns>Its runs, or an empty list when the test is not in the window.</returns>
    /// <remarks>
    /// <para>
    /// The session is the unit of independence in this data; the attempt is not. A test that failed,
    /// retried and passed produces several <see cref="ExecutionRef"/> entries that are neither
    /// independent of each other nor independently informative, and any gate or rate that counts them
    /// separately is claiming a sample size it does not have.
    /// </para>
    /// <para>
    /// Each run is represented by its deciding attempt — the highest attempt number recorded for the
    /// fingerprint in that session — so <see cref="ExecutionRef.Failed"/> on a run answers the same
    /// question <see cref="SessionOutcomes"/> answers about the session: did this test end it red.
    /// The two must never disagree, or the report would call a session green while flagging a test
    /// inside it as having blocked the build.
    /// </para>
    /// </remarks>
    public IReadOnlyList<ExecutionRef> RunsOf(string fingerprint) =>
        _runsByFingerprint.TryGetValue(fingerprint, out List<ExecutionRef>? runs) ? runs : [];

    /// <summary>
    /// Gets the runs of one test that ended in a verdict, newest session first — one entry per
    /// session.
    /// </summary>
    /// <param name="fingerprint">The test to look up.</param>
    /// <returns>Its judged runs, or an empty list when the test never recorded a verdict.</returns>
    /// <remarks>
    /// <para>
    /// <see cref="RunsOf"/> with the runs whose deciding attempt was skipped, inconclusive or never
    /// executed left out. Those runs are appearances — the test was in the session — but they say
    /// nothing about whether it works, and a reader told a test <i>passed</i> the previous
    /// nineteen runs is being told nineteen verdicts, not nineteen appearances.
    /// </para>
    /// <para>
    /// Filtered on the run's deciding attempt and not on any attempt in the session, so that
    /// <see cref="ExecutionRef.Failed"/> on a judged run still answers the question
    /// <see cref="SessionOutcomes"/> answers about the session. A run whose last attempt was
    /// skipped after an earlier one failed is a run the session did not end red on, and it is not
    /// listed here as a failure.
    /// </para>
    /// <para>
    /// Kept here rather than filtered by its one consumer, because "did this test appear" is a
    /// definition and not a query, and two definitions of it is how the latest-run section and a
    /// finding come to count one history two ways.
    /// </para>
    /// </remarks>
    public IReadOnlyList<ExecutionRef> VerdictRunsOf(string fingerprint) =>
        _verdictRunsByFingerprint.TryGetValue(fingerprint, out List<ExecutionRef>? runs) ? runs : [];

    /// <summary>
    /// Gets how many distinct sessions a test ran in.
    /// </summary>
    /// <param name="fingerprint">The test to look up.</param>
    /// <returns>The session count, or zero when the test is not in the window.</returns>
    /// <remarks>
    /// The denominator every per-test floor is applied to. Counted in sessions rather than in
    /// executions because a single session that retried five times would otherwise clear a floor of
    /// five on its own, which is the opposite of what a floor is for.
    /// </remarks>
    public int SessionsRunIn(string fingerprint) => _sessionsRunIn.GetValueOrDefault(fingerprint);

    /// <summary>
    /// Gets the oldest session in which any attempt of a test ran to a verdict.
    /// </summary>
    /// <param name="fingerprint">The test to look up.</param>
    /// <returns>That session's position in the window, or -1 when the test never reached a verdict.</returns>
    /// <remarks>
    /// The run a failure mode's newness is measured from. Any attempt counts, not only the deciding
    /// one: a first attempt that failed is where a mode can first appear even when a retry was skipped.
    /// A skipped appearance does not count, because the test could not have failed there.
    /// </remarks>
    public int OldestVerdictSessionOf(string fingerprint)
    {
        IReadOnlyList<ExecutionRef> executions = ExecutionsOf(fingerprint);

        // Newest first, so the oldest verdict is the last one found walking back from the end.
        for (int i = executions.Count - 1; i >= 0; i--)
        {
            if (executions[i].HasVerdict)
                return executions[i].SessionIndex;
        }

        return -1;
    }

    /// <summary>
    /// Gets the display identity of one test.
    /// </summary>
    /// <param name="fingerprint">The test to look up.</param>
    /// <returns>Its reference, or <see langword="null"/> when the test is not in the window.</returns>
    public TestReference? ReferenceFor(string fingerprint) =>
        _references.TryGetValue(fingerprint, out TestReference? reference) ? reference : null;

    /// <summary>
    /// Gets the position of a session in the window; 0 is the newest.
    /// </summary>
    /// <param name="sessionId">The session to look up.</param>
    /// <returns>Its position, or -1 when it is not in the window.</returns>
    public int PositionOf(Guid sessionId) =>
        _sessionPositions.TryGetValue(sessionId, out int position) ? position : -1;

    /// <summary>
    /// Gets the fingerprints present in a given session, in ordinal order.
    /// </summary>
    /// <param name="session">The session to inspect.</param>
    /// <returns>The distinct fingerprints it executed.</returns>
    public static IReadOnlyList<string> FingerprintsIn(TestSession session) =>
        session.Executions
            .Select(e => e.Identity.Key)
            .Where(f => f is { Length: > 0 })
            .Distinct(StringComparer.Ordinal)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Gets the session of the newest execution in a set.
    /// </summary>
    /// <param name="references">The executions to reduce; must not be empty.</param>
    /// <returns>The session the newest of them ran in.</returns>
    /// <remarks>
    /// Sessions are ordered newest first, so the newest execution is the one carrying the lowest
    /// index. Chosen on index rather than on <see cref="TestSession.StartedAt"/> so that the pick
    /// stays the one every provider made before the recency term was counted in days, and stays
    /// deterministic on a store whose clock disagrees with its own ordering.
    /// </remarks>
    public static TestSession NewestSession(IEnumerable<ExecutionRef> references)
    {
        ExecutionRef? newest = null;

        foreach (ExecutionRef reference in references)
        {
            if (newest == null || reference.SessionIndex < newest.SessionIndex)
                newest = reference;
        }

        return newest == null
            ? throw new ArgumentException("No executions to date a finding by.", nameof(references))
            : newest.Session;
    }

    /// <summary>
    /// Gets how often a test ran relative to how many sessions it could have run in.
    /// </summary>
    /// <param name="fingerprint">The test to measure.</param>
    /// <returns>A value in [0,1].</returns>
    /// <remarks>
    /// <para>
    /// A test that runs in every session is worth more attention than one that runs occasionally,
    /// because it costs the whole team on every build.
    /// </para>
    /// <para>
    /// Counted in sessions, not executions. A retried test records an execution per attempt, so
    /// dividing attempts by sessions would read a test that runs in a quarter of builds and retries
    /// four times as one that runs in every build — and would do it worst for exactly the tests the
    /// retry findings already report.
    /// </para>
    /// </remarks>
    public double RunFrequencyOf(string fingerprint)
    {
        if (Window.SessionCount == 0)
            return 0;

        return Math.Min(1.0, (double)_sessionsRunIn.GetValueOrDefault(fingerprint) / Window.SessionCount);
    }

    /// <summary>
    /// Gets the fraction of the sessions a test failed in that it ended red.
    /// </summary>
    /// <param name="fingerprint">The test to measure.</param>
    /// <returns>A value in [0,1]; zero when the test never failed.</returns>
    /// <remarks>
    /// <para>
    /// Separates a test that fails and blocks the build from one whose failures are always masked by
    /// a retry. Both are worth fixing; only the first is stopping anyone today.
    /// </para>
    /// <para>
    /// Both counts are sessions, for the reason <see cref="RunFrequencyOf"/> gives: a retried run
    /// records an execution per attempt, so counting attempts put every masked failure in the
    /// denominator and none in the numerator, and a test that failed four times in one green session
    /// and once in a red one scored 0.20 where the occasions say 0.50. The bias ran hardest against
    /// the tests the retry findings report, and it made this term disagree about its unit with the
    /// one immediately above it in the same scorer.
    /// </para>
    /// <para>
    /// Blocking means <em>this</em> test ended the session red, read off its deciding attempt via
    /// <see cref="RunsOf"/>. Asking instead whether the session ended red — as this did — credited a
    /// test whose every failure was masked with blocking the build whenever some other test failed
    /// finally in the same session, which is the opposite of the separation above.
    /// </para>
    /// </remarks>
    public double BlockingRateOf(string fingerprint)
    {
        int failedSessions = 0;
        int lastFailedSession = -1;

        // Executions arrive grouped by session, so a session is new to the tally only when the last
        // failure counted came from a different one. The same walk Build takes, and for the same
        // reason: a retried run must not count as several occasions.
        foreach (ExecutionRef reference in ExecutionsOf(fingerprint))
        {
            if (!reference.Failed || reference.SessionIndex == lastFailedSession)
                continue;

            failedSessions++;
            lastFailedSession = reference.SessionIndex;
        }

        if (failedSessions == 0)
            return 0;

        int blocking = 0;

        foreach (ExecutionRef run in RunsOf(fingerprint))
        {
            if (run.Failed)
                blocking++;
        }

        // A run that failed is a session the test failed in, so the numerator cannot outrun the
        // denominator and the ratio needs no clamping.
        return (double)blocking / failedSessions;
    }

    /// <summary>
    /// Gets how recently a test last did the thing a provider cares about.
    /// </summary>
    /// <param name="lastOccurrenceAt">When the session holding the last occurrence started.</param>
    /// <param name="windowEnd">
    /// When the newest session in the window started — <see cref="AnalysisWindow.To"/>.
    /// </param>
    /// <param name="sessionsSinceLastOccurrence">
    /// Sessions elapsed since the last occurrence, for the fallback below.
    /// </param>
    /// <returns>
    /// A value in [0,1], halving every <see cref="LocalAnalysisConstants.RecencyHalfLifeDays"/>.
    /// Zero only where the occurrence can be placed neither in time nor in the window.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Decays rather than cuts off, so a test that misbehaved a week ago still registers — quietly —
    /// instead of vanishing from the report the moment it drops out of an arbitrary recent slice.
    /// </para>
    /// <para>
    /// Measured in wall-clock time and not in session index, because sessions are not equally spaced
    /// and an index is therefore not a duration. Twenty sessions of <c>dotnet watch test</c> fit in
    /// one afternoon and twenty CI runs can span three weeks; counting index decayed a finding from
    /// forty minutes ago exactly as hard as one from ten days ago, in the one term whose whole job
    /// is to tell them apart.
    /// </para>
    /// <para>
    /// Elapsed time is measured against the window's newest session and never against a clock. The
    /// window carries its boundaries as data precisely so that nothing downstream reads one, and a
    /// <c>UtcNow</c> here would make two runs over an unchanged store disagree — which is the
    /// determinism <see cref="FindingOrder"/> and every fixture rest on.
    /// </para>
    /// <para>
    /// The session form survives as a fallback for a stamp that is not a time at all — one left at
    /// <see langword="default"/>, or one that postdates the newest session in the window it belongs
    /// to. The test for that is deliberately absolute and not a comparison against the window's own
    /// span: <see cref="AnalysisWindow.From"/> is the oldest selected session's stamp, so a session
    /// whose start was never populated <em>becomes</em> that boundary, and bounding against the span
    /// would let the one stamp that needs catching decide what counts as plausible. It would read as
    /// exactly as old as the window and decay to nothing, which is the opposite of falling back.
    /// </para>
    /// <para>
    /// That arm is a fallback for a stamp the window chose to keep, and not the defence against a
    /// store one clock writes ahead of another. It cannot be: a session ahead of every other one is
    /// the newest, so it <em>becomes</em> <see cref="AnalysisWindow.To"/> and passes its own test
    /// while every other finding is aged against it. Deciding which stamps can be believed is the
    /// window's job, and <see cref="Xping.Core.Triage.Windowing.WindowResolver"/> settles it before this index exists.
    /// </para>
    /// <para>
    /// A fallback and deliberately not a <c>Math.Max</c> floor over both forms: the floor would hold
    /// a finding eight days back at index five to 0.50 rather than 0.16, reinstating in the
    /// sparse-CI direction exactly the over-weighting this measure exists to remove.
    /// </para>
    /// </remarks>
    public static double Recency(
        DateTime? lastOccurrenceAt,
        DateTime? windowEnd,
        int sessionsSinceLastOccurrence)
    {
        // An undated session falls through to the position-based measure below.
        // Nothing this report can read predates Unix time, so a stamp below it was never written
        // rather than being very old. Compared on ticks, like the subtraction below: consulting the
        // machine's zone here would make the score depend on where the report ran, which is the
        // same class of mistake as reading a clock.
        if (lastOccurrenceAt is { } at && windowEnd is { } end && at >= DateTime.UnixEpoch && at <= end)
            return Math.Pow(
                0.5,
                (end - at).TotalDays / LocalAnalysisConstants.RecencyHalfLifeDays);

        // A session the index never saw answers -1, and an occurrence that can be placed neither in
        // time nor in the window is one nothing here can date. The answer is the least recency and
        // not the most: clamping the position up to zero would read the unknown as the newest
        // session and score it 1.00, ranking a finding nothing can place above this morning's
        // failure on the one term that is supposed to say how fresh it is.
        if (sessionsSinceLastOccurrence < 0)
            return 0;

        return Math.Pow(
            0.5,
            sessionsSinceLastOccurrence / LocalAnalysisConstants.RecencyHalfLifeSessions);
    }

    /// <summary>
    /// Builds the index for a window.
    /// </summary>
    /// <param name="window">The sessions under analysis.</param>
    /// <returns>The index.</returns>
    public static TestIndex Build(AnalysisWindow window)
    {
        var byFingerprint = new Dictionary<string, List<ExecutionRef>>(StringComparer.Ordinal);
        var runsByFingerprint = new Dictionary<string, List<ExecutionRef>>(StringComparer.Ordinal);
        var sessionsRunIn = new Dictionary<string, int>(StringComparer.Ordinal);
        var references = new Dictionary<string, TestReference>(StringComparer.Ordinal);
        var sessionPositions = new Dictionary<Guid, int>();

        for (int position = 0; position < window.Sessions.Count; position++)
        {
            TestSession session = window.Sessions[position];
            sessionPositions[session.SessionId] = position;

            for (int index = 0; index < session.Executions.Count; index++)
            {
                TestExecution execution = session.Executions[index];
                string fingerprint = execution.Identity.Key;
                if (string.IsNullOrEmpty(fingerprint))
                    continue;

                if (!byFingerprint.TryGetValue(fingerprint, out List<ExecutionRef>? executions))
                {
                    executions = [];
                    byFingerprint[fingerprint] = executions;
                }

                if (!runsByFingerprint.TryGetValue(fingerprint, out List<ExecutionRef>? runs))
                {
                    runs = [];
                    runsByFingerprint[fingerprint] = runs;
                }

                var reference = new ExecutionRef(session, position, index, execution);

                // Sessions are walked one at a time, so a fingerprint's executions arrive grouped by
                // session: the session count only advances when the last one recorded came from a
                // different session, and never counts a retry twice.
                if (executions.Count == 0 || executions[^1].SessionIndex != position)
                {
                    sessionsRunIn[fingerprint] = sessionsRunIn.GetValueOrDefault(fingerprint) + 1;
                    runs.Add(reference);
                }
                else if (AttemptOf(execution) >= AttemptOf(runs[^1].Execution))
                {
                    // Same session, so this attempt replaces the run's representative when it is at
                    // least as late. Attempts are not guaranteed to arrive in order, and the
                    // comparison is `>=` rather than `>` for the reason SessionOutcomes gives: on
                    // equal attempt numbers the last one recorded is the one that session ended on.
                    runs[^1] = reference;
                }

                executions.Add(reference);

                // Sessions are walked newest first, so the first identity seen for a fingerprint is
                // the most recent one. That matters after a rename: the report should show what the
                // test is called now, not what it was called a fortnight ago.
                if (!references.ContainsKey(fingerprint))
                    references[fingerprint] = ToReference(execution);
            }
        }

        var fingerprints = byFingerprint.Keys.OrderBy(f => f, StringComparer.Ordinal).ToList();

        // Derived from the runs once they are settled, because a run's verdict is a property of
        // its deciding attempt and that is only known after every attempt in the session was seen.
        var verdictRunsByFingerprint = new Dictionary<string, List<ExecutionRef>>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, List<ExecutionRef>> entry in runsByFingerprint)
            verdictRunsByFingerprint[entry.Key] = entry.Value.Where(run => run.HasVerdict).ToList();

        return new TestIndex(
            window,
            byFingerprint,
            runsByFingerprint,
            verdictRunsByFingerprint,
            sessionsRunIn,
            references,
            sessionPositions,
            fingerprints);
    }

    /// <summary>
    /// Reads the attempt number an execution recorded, defaulting an unretried run to its first.
    /// </summary>
    /// <remarks>
    /// The same reading <see cref="SessionOutcomes"/> takes. An adapter that never retried records no
    /// retry block at all, and that run is its own deciding attempt.
    /// </remarks>
    internal static int AttemptOf(TestExecution execution) => execution.Attempt.Number;

    private static TestReference ToReference(TestExecution execution)
    {
        TestIdentity identity = execution.Identity;

        return new TestReference(
            identity.Key,
            identity.FullyQualifiedName,
            identity.DisplayName ?? identity.FullyQualifiedName,
            identity.Source?.File,
            identity.Source?.Line,
            identity.Assembly ?? string.Empty);
    }
}
