// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Evidence.Sessions;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Capture;

/// <summary>Reads selected groups' sessions (Spec 080 §6.2, §6.4).</summary>
internal static class CaptureReader
{
    /// <summary>Reads a selection, drops what another group replaces, and stamps the rest.</summary>
    public static async Task<CaptureRead> ReadAsync(CaptureSelection selection, ImportContext context, CancellationToken ct)
    {
        List<Diagnostic> diagnostics = [];
        List<GroupSession> sessions = [];
        List<string> failed = [];
        foreach (CaptureGroup group in selection.Groups)
        {
            foreach (string file in group.SessionFiles)
            {
                ImportResult result = await SessionImporter.ReadAsync(file, ct).ConfigureAwait(false);
                if (result.HasErrors || result.Sessions.Count == 0)
                {
                    string reason = result.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.Message
                        ?? "it holds no session.";
                    diagnostics.Add(ImportDiagnostics.CaptureSessionUnreadable(file, reason));
                    failed.Add(file);
                    continue;
                }

                sessions.Add(new GroupSession(group, file, result.Sessions[0], result.Diagnostics));
            }
        }

        (List<GroupSession> kept, int superseded) = selection.Mode switch
        {
            CaptureSelectionMode.ThisRun => Supersede(sessions),
            CaptureSelectionMode.Latest => (DropOlderRuns(sessions), 0),
            _ => (sessions, 0),
        };

        List<(TestSession Session, string File)> read = [];
        foreach (GroupSession item in kept)
        {
            TestSession session = SessionStamping.Stamp(item.Session, context);
            read.Add((session, item.File));
            diagnostics.AddRange(item.Diagnostics);
            if (ImportDiagnostics.TestsWithoutFingerprint(item.File, [session]) is { } unfingerprinted)
                diagnostics.Add(unfingerprinted);
        }

        if (selection.Folder is { } folder)
            AddSelectionDiagnostics(selection, folder, superseded, context, diagnostics);

        return new CaptureRead(read, failed, diagnostics);
    }

    private static void AddSelectionDiagnostics(
        CaptureSelection selection, string folder, int superseded, ImportContext context, List<Diagnostic> diagnostics)
    {
        if (selection.Mode == CaptureSelectionMode.Latest && context.Run is not null && selection.Groups.Count > 0)
            diagnostics.Add(ImportDiagnostics.CaptureGroupsSelectedByTime(folder, selection.Groups.Count));

        var counts = new Dictionary<SessionSkipReason, int>(selection.NotSelected);
        if (superseded > 0)
            counts[SessionSkipReason.Superseded] = superseded;
        if (counts.Count > 0)
            diagnostics.Add(ImportDiagnostics.CaptureGroupsNotSelected(folder, counts));
    }

    // Spec 022 §7.1 rule 4: an earlier run attempt's execution gives way when a later attempt's
    // session with the same environment key covers its (assembly, target).
    private static (List<GroupSession> Kept, int Superseded) Supersede(List<GroupSession> sessions)
    {
        List<GroupSession> kept = [];
        foreach (GroupSession item in sessions)
        {
            TestExecution[] executions =
            [
                .. item.Session.Executions.Where(e => e.Identity.Assembly is null
                    || !sessions.Any(later => later.RunAttempt > item.RunAttempt
                        && string.Equals(later.Session.Environment?.Key, item.Session.Environment?.Key, StringComparison.Ordinal)
                        && later.Projects.Contains((e.Identity.Assembly!, e.Target)))),
            ];

            // An empty session stays: it can be the partial one (Spec 023 §5.7).
            if (executions.Length > 0 || item.Session.Executions.Count == 0)
                kept.Add(item.With(executions));
        }

        // A group counts only when all its sessions gave way.
        int superseded = sessions.Select(s => s.Group).Except(kept.Select(s => s.Group)).Count();
        return (kept, superseded);
    }

    // §6.2, local: a test a newer group ran first gives way in every older group, its re-runs with
    // it. Two assemblies or environments that are both known and differ are two tests; JUnit outside
    // .NET has no assembly, so an absent one matches any.
    private static List<GroupSession> DropOlderRuns(List<GroupSession> sessions)
    {
        Dictionary<(string Key, string? Target), HashSet<(string? Assembly, string? Environment)>> newer = [];
        bool Replaced(TestExecution execution, string? environment) =>
            newer.TryGetValue((execution.Identity.Key, execution.Target), out var places)
            && places.Any(p => MaySame(p.Assembly, execution.Identity.Assembly, StringComparison.OrdinalIgnoreCase)
                && MaySame(p.Environment, environment, StringComparison.Ordinal));

        Dictionary<string, TestExecution[]> executions = new(StringComparer.Ordinal);
        foreach (IGrouping<CaptureGroup, GroupSession> group in sessions
            .GroupBy(s => s.Group)
            .OrderByDescending(g => g.Key.Summary.StartedAt)
            .ThenByDescending(g => g.Key.Directory, StringComparer.Ordinal))
        {
            foreach (GroupSession item in group)
                executions[item.File] = [.. item.Session.Executions.Where(e => !Replaced(e, item.Session.Environment?.Key))];

            // After the whole group: its own sessions never replace each other.
            foreach (GroupSession item in group)
            {
                foreach (TestExecution execution in item.Session.Executions.Where(e => e.Attempt.Origin != AttemptOrigin.XpingRerun))
                {
                    if (!newer.TryGetValue((execution.Identity.Key, execution.Target), out var places))
                        newer[(execution.Identity.Key, execution.Target)] = places = [];
                    places.Add((execution.Identity.Assembly, item.Session.Environment?.Key));
                }
            }
        }

        // An empty session stays: it can be the partial one (Spec 023 §5.7).
        return
        [
            .. sessions
                .Where(s => executions[s.File].Length > 0 || s.Session.Executions.Count == 0)
                .Select(s => s.With(executions[s.File])),
        ];
    }

    private static bool MaySame(string? a, string? b, StringComparison comparison) =>
        a is null || b is null || string.Equals(a, b, comparison);

    private sealed record GroupSession(
        CaptureGroup Group, string File, TestSession Session, IReadOnlyList<Diagnostic> Diagnostics)
    {
        public int? RunAttempt => Session.Run?.RunAttempt ?? Group.Summary.Run?.RunAttempt;

        public HashSet<(string Assembly, string? Target)> Projects { get; } =
            [.. Session.Executions.Where(e => e.Identity.Assembly is not null).Select(e => (e.Identity.Assembly!, e.Target))];

        public GroupSession With(TestExecution[] executions) =>
            executions.Length == Session.Executions.Count ? this : this with { Session = Session with { Executions = executions } };
    }
}

/// <summary>What reading a selection gave.</summary>
/// <param name="Sessions">The sessions, stamped, in group and file order.</param>
/// <param name="FailedFiles">Session files that can't be read.</param>
/// <param name="Diagnostics">XPD033 per unreadable file, each file's own, then XPD035 and XPD034.</param>
internal sealed record CaptureRead(
    IReadOnlyList<(TestSession Session, string File)> Sessions,
    IReadOnlyList<string> FailedFiles,
    IReadOnlyList<Diagnostic> Diagnostics);
