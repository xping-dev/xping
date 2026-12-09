// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;

namespace Xping.Cli.Check;

/// <summary>One changed file with a head side and its modification time on disk (Spec 039 §6 step 1).</summary>
/// <param name="Path">Repo-relative, with <c>/</c>.</param>
/// <param name="IsTest">Its role is <c>Test</c> (§6 step 2).</param>
/// <param name="Modified">Its <c>lstat</c> modification time.</param>
internal sealed record ChangedFileTime(string Path, bool IsTest, DateTimeOffset Modified);

/// <summary>What <see cref="ResultFreshness.Check"/> found.</summary>
internal abstract record FreshnessResult
{
    private FreshnessResult()
    {
    }

    /// <summary>No edit is later than the results it is compared with, or there are no results.</summary>
    public static FreshnessResult Fresh { get; } = new FreshResult();

    /// <summary>No session has a time: nothing to compare with (the pipeline logs a verbose line).</summary>
    public static FreshnessResult NoTimes { get; } = new NoTimesResult();

    /// <summary>At least one edit is later than its compared time: XPD054.</summary>
    /// <param name="Diagnostic">The XPD054 warning.</param>
    internal sealed record Stale(Diagnostic Diagnostic) : FreshnessResult;

    private sealed record FreshResult : FreshnessResult;

    private sealed record NoTimesResult : FreshnessResult;
}

/// <summary>
/// Spec 039 §6: whether the results predate the changes. Pure: the pipeline reads the modification
/// times, so this is testable without a file system.
/// </summary>
internal static class ResultFreshness
{
    /// <summary>Compares each edit with the oldest end of the sessions that cover it.</summary>
    /// <param name="run">The assembled results.</param>
    /// <param name="edits">The changed test and production files with their modification times.</param>
    /// <returns>Fresh, NoTimes, or Stale with XPD054.</returns>
    public static FreshnessResult Check(TestRun run, IReadOnlyList<ChangedFileTime> edits)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(edits);

        // No results at all: "Results: none." already says it.
        if (run.Sessions.Count == 0)
            return FreshnessResult.Fresh;

        (TestSession Session, DateTimeOffset End)[] timed =
        [
            .. run.Sessions
                .Select(session => (Session: session, End: End(session)))
                .Where(entry => entry.End is not null)
                .Select(entry => (entry.Session, entry.End!.Value)),
        ];
        if (timed.Length == 0)
            return FreshnessResult.NoTimes;

        // Spec 022 §7.2 keeps older sessions for projects a re-run didn't cover: anything not tied
        // to a session may be built into any of them, so the oldest end counts.
        DateTimeOffset oldest = timed.Min(entry => entry.End);

        (ChangedFileTime Edit, DateTimeOffset Compared)[] stale =
        [
            .. edits
                .Select(edit => (Edit: edit, Compared: edit.IsTest ? OldestRunning(timed, edit.Path) ?? oldest : oldest))
                .Where(entry => entry.Edit.Modified > entry.Compared)
                .OrderByDescending(entry => entry.Edit.Modified)
                .ThenBy(entry => entry.Edit.Path, StringComparer.Ordinal),
        ];
        if (stale.Length == 0)
            return FreshnessResult.Fresh;

        (ChangedFileTime newest, DateTimeOffset compared) = stale[0];
        int others = stale.Length - 1;
        string more = others switch
        {
            0 => string.Empty,
            1 => " (and 1 other file)",
            _ => string.Create(CultureInfo.InvariantCulture, $" (and {others} other files)"),
        };
        string at = compared.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        return new FreshnessResult.Stale(DiagnosticCodes.Create(
            DiagnosticCodes.ResultsPredateChanges,
            $"Results predate your changes: `{newest.Path}`{more} changed after the test run that covers it ended ({at}). Re-run the tests, then check again."));
    }

    // A test file some session ran tests from: a re-run of one target only keeps the other
    // target's older session, which still holds the old code.
    private static DateTimeOffset? OldestRunning((TestSession Session, DateTimeOffset End)[] timed, string path)
    {
        DateTimeOffset? oldest = null;
        foreach ((TestSession session, DateTimeOffset end) in timed)
        {
            if (session.Executions.Any(execution => SamePath(execution.Identity.Source?.File, path)) && (oldest is null || end < oldest))
                oldest = end;
        }

        return oldest;
    }

    private static bool SamePath(string? sessionPath, string path) =>
        sessionPath is not null && string.Equals(sessionPath.Replace('\\', '/'), path, StringComparison.Ordinal);

    // endedAt, else startedAt; stored in UTC (Spec 001).
    private static DateTimeOffset? End(TestSession session) =>
        (session.EndedAt ?? session.StartedAt) is { } time
            ? new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc))
            : null;
}
