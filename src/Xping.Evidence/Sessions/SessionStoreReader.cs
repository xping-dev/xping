// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Store.Internals;

namespace Xping.Evidence.Sessions;

/// <summary>Selects the current run's sessions from a session store (Spec 022 §7).</summary>
/// <remarks>
/// <para>
/// A session is selected only on a positive sign that it belongs to this run. In CI (the context has
/// a run) that sign is the session's own <c>run</c>: provider, run id and attempt. Locally it is time:
/// the newest group of sessions that follow each other with gaps of at most <see cref="RunGap"/>,
/// newest session per project.
/// </para>
/// <para>
/// Pure and deterministic: files are walked newest first by the time in their name, ties by name.
/// The clock is never used; sessions are compared with each other, never with now.
/// </para>
/// </remarks>
public sealed class SessionStoreReader
{
    /// <summary>
    /// The longest gap between one session's end and the run's earliest start so far that still
    /// chains it into the run (§7.2).
    /// </summary>
    internal static readonly TimeSpan RunGap = TimeSpan.FromMinutes(2);

    /// <summary>The longest test host session supported; bounds which files are opened (§7.2 step 3).</summary>
    internal static readonly TimeSpan MaxSessionLength = TimeSpan.FromHours(24);

    private readonly Func<string, CancellationToken, Task<ImportResult>> _read;

    /// <summary>Creates a reader that reads files as <paramref name="importer"/> does.</summary>
    /// <param name="importer">The session importer.</param>
    public SessionStoreReader(SessionImporter importer)
    {
        ArgumentNullException.ThrowIfNull(importer);
        _read = SessionImporter.ReadAsync;
    }

    /// <summary>Creates a reader with its own file read, so tests can count opens.</summary>
    internal SessionStoreReader(Func<string, CancellationToken, Task<ImportResult>> read) => _read = read;

    /// <summary>Selects the current run's sessions from a sessions directory.</summary>
    /// <param name="sessionsDirectory">The store's <c>sessions/</c> directory.</param>
    /// <param name="context">The import context; a run makes it CI mode.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The selected sessions, stamped, newest first; the files they came from; and the diagnostics.
    /// A directory that doesn't exist gives an empty selection without a diagnostic.
    /// </returns>
    public async Task<StoreSelection> SelectAsync(string sessionsDirectory, ImportContext context, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionsDirectory);
        ArgumentNullException.ThrowIfNull(context);

        if (!Directory.Exists(sessionsDirectory))
            return new StoreSelection([], [], []);

        List<Diagnostic> diagnostics = [];
        if (List(sessionsDirectory, diagnostics) is not { } walk)
            return new StoreSelection([], [], diagnostics);

        async Task<Candidate?> ReadAsync(StoredFile file)
        {
            ImportResult result = await _read(file.Path, cancellationToken).ConfigureAwait(false);
            if (result.HasErrors || result.Sessions.Count == 0)
            {
                string reason = result.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.Message
                    ?? "it holds no session.";
                diagnostics.Add(ImportDiagnostics.StoredSessionUnreadable(file.Path, reason));
                return null;
            }

            TestSession session = result.Sessions[0];

            // An empty session neither starts nor breaks a run, as the store's own reads skip it.
            return session.Executions.Count == 0 ? null : new Candidate(file, session, result.Diagnostics);
        }

        IReadOnlyList<Candidate> selected;
        DateTime? floor = null;
        if (context.Run is { } run)
        {
            List<Candidate> read = [];
            foreach (StoredFile file in walk)
            {
                if (await ReadAsync(file).ConfigureAwait(false) is { } candidate)
                    read.Add(candidate);
            }

            selected = await SelectForRunAsync(read, run, sessionsDirectory, diagnostics).ConfigureAwait(false);
        }
        else
        {
            (selected, floor) = await SelectLatestRunAsync(walk, ReadAsync).ConfigureAwait(false);
        }

        return Stamp(selected, floor, context, diagnostics);
    }

    // Lists the session files in walk order: newest name time first, ties by name. A name without a
    // readable time is XPD033 and never opened. Null when the directory can't be listed.
    private static List<StoredFile>? List(string directory, List<Diagnostic> diagnostics)
    {
        string[] paths;
        try
        {
            paths = Directory.GetFiles(directory, SessionFileName.SearchPattern);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            diagnostics.Add(ImportDiagnostics.SessionsDirectoryUnlistable(directory, e.Message));
            return null;
        }

        List<StoredFile> files = [];
        foreach (string path in paths.Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(path);

            // A write in progress (.tmp) never matches; Windows' short-name matching could let one in.
            if (!name.EndsWith(SessionFileName.Suffix, StringComparison.Ordinal))
                continue;

            if (SessionFileName.TryParseStartedAt(name, out DateTime nameTime))
                files.Add(new StoredFile(path, name, nameTime));
            else
                diagnostics.Add(ImportDiagnostics.StoredSessionUnreadable(path, "its name has no readable time, so it can't be placed in a run. The SDK never writes such a name."));
        }

        return [.. files.OrderByDescending(f => f.NameTime).ThenBy(f => f.Name, StringComparer.Ordinal)];
    }

    // §7.1: the run's own sessions, by their run; run-less ones by time only when nothing matches.
    private static async Task<IReadOnlyList<Candidate>> SelectForRunAsync(
        List<Candidate> read, RunContext run, string directory, List<Diagnostic> diagnostics)
    {
        var counts = new Dictionary<SessionSkipReason, int>();
        void Count(SessionSkipReason reason, int count = 1) =>
            counts[reason] = counts.GetValueOrDefault(reason) + count;

        List<Candidate> matching = [];
        List<Candidate> runless = [];
        foreach (Candidate candidate in read)
        {
            if (candidate.Session.Run is not { } own)
                runless.Add(candidate);
            else if (Mismatch(own, run) is { } reason)
                Count(reason);
            else
                matching.Add(candidate);
        }

        IReadOnlyList<Candidate> selected = [];
        if (matching.Count > 0 || run.RunAttempt > 1)
        {
            // A run-less session can't be placed in an attempt, so a re-run never reads one (Spec
            // 082 §5.1); otherwise the run's own sessions are the positive sign it lacks.
            if (runless.Count > 0)
                Count(SessionSkipReason.NoRunRecorded, runless.Count);

            selected = Supersede(matching, Count);
        }
        else if (runless.Count > 0)
        {
            Dictionary<StoredFile, Candidate> byFile = runless.ToDictionary(c => c.File);
            (selected, _) = await SelectLatestRunAsync(
                [.. runless.Select(c => c.File)],
                file => Task.FromResult<Candidate?>(byFile[file])).ConfigureAwait(false);
        }

        if (runless.Count > 0 && matching.Count == 0 && selected.Count > 0)
            diagnostics.Add(ImportDiagnostics.StoredSessionsSelectedByTime(directory, selected.Count));

        if (counts.Count > 0)
            diagnostics.Add(ImportDiagnostics.StoredSessionsNotSelected(directory, counts));

        return selected;
    }

    /// <summary>Why a session's or capture group's run is not the context's (§7.1 rules 2–3); null when it is.</summary>
    internal static SessionSkipReason? Mismatch(RunContext own, RunContext run)
    {
        if (own.Provider != run.Provider
            || own.RunId is null
            || !string.Equals(own.RunId, run.RunId, StringComparison.Ordinal))
        {
            return SessionSkipReason.AnotherRun;
        }

        // On one side only, the SDK's detection and Spec 008's disagree: no positive sign.
        if (own.RunAttempt is null != run.RunAttempt is null)
            return SessionSkipReason.AttemptNotRecorded;

        // An earlier attempt is this run's: a leg "Re-run failed jobs" didn't repeat keeps it.
        return own.RunAttempt > run.RunAttempt ? SessionSkipReason.LaterAttempt : null;
    }

    // §7.1 step 4: an earlier attempt's execution gives way when a later attempt's session with the
    // same environment key covers its (assembly, target). A leg that wasn't re-run is not covered.
    private static List<Candidate> Supersede(List<Candidate> matching, Action<SessionSkipReason, int> count)
    {
        List<Candidate> selected = [];
        foreach (Candidate candidate in matching)
        {
            int? attempt = candidate.Session.Run!.RunAttempt;
            TestExecution[] kept =
            [
                .. candidate.Session.Executions.Where(e => e.Identity.Assembly is null
                    || !matching.Any(later => later.Session.Run!.RunAttempt > attempt
                        && string.Equals(later.Session.Environment?.Key, candidate.Session.Environment?.Key, StringComparison.Ordinal)
                        && later.Projects.Contains(Project(e)))),
            ];

            if (kept.Length == 0)
                count(SessionSkipReason.Superseded, 1);
            else
                selected.Add(candidate.With(kept));
        }

        return selected;
    }

    // §7.2: the newest run by time, newest session per project; and the run's start.
    private static async Task<(IReadOnlyList<Candidate> Selected, DateTime? Floor)> SelectLatestRunAsync(
        IReadOnlyList<StoredFile> walk, Func<StoredFile, Task<Candidate?>> read)
    {
        int next = 0;
        Candidate? anchor = null;
        while (anchor is null && next < walk.Count)
            anchor = await read(walk[next++]).ConfigureAwait(false);

        if (anchor is null)
            return ([], null);

        DateTime floor = anchor.Start;
        List<Candidate> run = [anchor];
        List<Candidate> waiting = [];
        for (; next < walk.Count; next++)
        {
            // A session ends at most MaxSessionLength after its name time, so this file and every
            // older one can't reach the floor: don't open them.
            if (walk[next].NameTime < floor - RunGap - MaxSessionLength)
                break;

            if (await read(walk[next]).ConfigureAwait(false) is not { } candidate)
                continue;

            waiting.Add(candidate);
            floor = Join(run, waiting, floor);
        }

        // Newest start first: a re-run of a project replaces the run's older session of it.
        HashSet<(string Assembly, string? Target)> seen = [];
        List<Candidate> selected = [];
        IEnumerable<Candidate> newestFirst = run
            .OrderByDescending(c => c.Start)
            .ThenByDescending(c => c.File.NameTime)
            .ThenBy(c => c.File.Name, StringComparer.Ordinal);
        foreach (Candidate candidate in newestFirst)
        {
            TestExecution[] kept = [.. candidate.Session.Executions.Where(e => e.Identity.Assembly is null || !seen.Contains(Project(e)))];
            foreach (TestExecution execution in kept.Where(e => e.Identity.Assembly is not null))
                seen.Add(Project(execution));

            if (kept.Length > 0)
                selected.Add(candidate.With(kept));
        }

        return ([.. selected.OrderByDescending(c => c.File.NameTime).ThenBy(c => c.File.Name, StringComparer.Ordinal)], floor);
    }

    // Moves every waiting session whose end reaches the floor into the run, lowering the floor as
    // each joins, until none does: the result doesn't depend on reading order.
    private static DateTime Join(List<Candidate> run, List<Candidate> waiting, DateTime floor)
    {
        bool joined;
        do
        {
            joined = false;
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                Candidate candidate = waiting[i];
                if (candidate.End < floor - RunGap)
                    continue;

                run.Add(candidate);
                waiting.RemoveAt(i);
                floor = candidate.Start < floor ? candidate.Start : floor;
                joined = true;
            }
        }
        while (joined);

        return floor;
    }

    private static StoreSelection Stamp(
        IReadOnlyList<Candidate> selected, DateTime? floor, ImportContext context, List<Diagnostic> diagnostics)
    {
        List<TestSession> sessions = [];
        List<string> files = [];
        List<Diagnostic> perFile = [];
        foreach (Candidate candidate in selected)
        {
            TestSession session = SessionStamping.Stamp(candidate.Session, context);
            sessions.Add(session);
            files.Add(candidate.File.Path);
            perFile.AddRange(candidate.Diagnostics);
            if (ImportDiagnostics.TestsWithoutFingerprint(candidate.File.Path, [session]) is { } unfingerprinted)
                perFile.Add(unfingerprinted);
        }

        // Unreadable files first, then each selected file's own, then the store's verdict.
        int verdicts = diagnostics.Count(d => d.Code is DiagnosticCodes.StoredSessionsNotSelected or DiagnosticCodes.StoredSessionsSelectedByTime);
        diagnostics.InsertRange(diagnostics.Count - verdicts, perFile);
        return new StoreSelection(sessions, files, diagnostics) { RunStart = floor };
    }

    private static (string Assembly, string? Target) Project(TestExecution execution) =>
        (execution.Identity.Assembly!, execution.Target);

    private sealed record StoredFile(string Path, string Name, DateTime NameTime);

    private sealed class Candidate(StoredFile file, TestSession session, IReadOnlyList<Diagnostic> diagnostics)
    {
        public StoredFile File { get; } = file;

        public TestSession Session { get; } = session;

        // XPD004s from the read; kept only when the session is selected.
        public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;

        public DateTime Start { get; } = session.StartedAt ?? file.NameTime;

        public DateTime End { get; } = session.EndedAt ?? session.StartedAt ?? file.NameTime;

        // The (assembly, target) pairs the file covers, before anything was dropped.
        public HashSet<(string Assembly, string? Target)> Projects { get; } =
            [.. session.Executions.Where(e => e.Identity.Assembly is not null).Select(Project)];

        public Candidate With(TestExecution[] executions) =>
            executions.Length == Session.Executions.Count
                ? this
                : new Candidate(File, Session with { Executions = executions }, Diagnostics);
    }
}

/// <summary>The sessions selected from a store (Spec 022 §7).</summary>
/// <param name="Sessions">The selected sessions, stamped, newest first.</param>
/// <param name="Files">The files they came from, in the same order.</param>
/// <param name="Diagnostics">XPD033 per unreadable file, each selected file's XPD004 and XPD005, then XPD035 and XPD034.</param>
public sealed record StoreSelection(
    IReadOnlyList<TestSession> Sessions,
    IReadOnlyList<string> Files,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>
    /// Gets when the latest run started (§7.2's floor); null in CI mode and when there is no run.
    /// Spec 080 §6.3 compares it with the capture groups.
    /// </summary>
    public DateTime? RunStart { get; init; }
}
