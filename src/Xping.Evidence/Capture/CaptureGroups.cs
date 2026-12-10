// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Evidence.Results;
using Xping.Evidence.Sessions;
using Xping.Session.Models.Runs;
using Xping.Session.Store.Internals;

namespace Xping.Evidence.Capture;

/// <summary>Recognizes and selects capture groups (Spec 080 §6.1, §6.2).</summary>
public static class CaptureGroups
{
    /// <summary>The capture folder's name, inside <c>.xping</c>.</summary>
    public const string FolderName = "capture";

    /// <summary>The name of a group's summary.</summary>
    public const string SummaryFileName = "summary.json";

    /// <summary>The capture folder of a repository.</summary>
    /// <param name="repositoryRoot">Its root.</param>
    /// <returns>The folder's full path, whether it exists or not.</returns>
    public static string FolderOf(string repositoryRoot) =>
        Path.Combine(Path.GetFullPath(repositoryRoot), ResultFileSystem.StoreDirectoryName, FolderName);

    /// <summary>Whether a directory is a capture folder: <c>capture</c> inside <c>.xping</c>.</summary>
    /// <param name="directory">The directory.</param>
    /// <returns>Whether it is one.</returns>
    public static bool IsCaptureFolder(DirectoryInfo directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return string.Equals(directory.Name, FolderName, StringComparison.Ordinal)
            && string.Equals(directory.Parent?.Name, ResultFileSystem.StoreDirectoryName, StringComparison.Ordinal);
    }

    /// <summary>Whether a directory is a group: it holds a capture <c>summary.json</c> (§6.1). Never throws.</summary>
    /// <param name="directory">The directory.</param>
    /// <returns>Whether it is one.</returns>
    public static bool IsGroup(string directory) =>
        CaptureSummaryReader.CanRead(Path.Combine(directory, SummaryFileName));

    /// <summary>Reads a group's summary and lists its sessions, without opening them.</summary>
    /// <param name="directory">A directory <see cref="IsGroup"/> accepts.</param>
    /// <param name="diagnostics">Gets the XPD033 of a group that can't be read.</param>
    /// <returns>The group; null when it can't be read.</returns>
    public static CaptureGroup? Read(string directory, ICollection<Diagnostic> diagnostics)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(diagnostics);

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (CaptureSummaryReader.Read(Path.Combine(full, SummaryFileName), out string? problem) is not { } summary)
        {
            diagnostics.Add(ImportDiagnostics.CaptureGroupUnreadable(full, problem!));
            return null;
        }

        string[] files;
        try
        {
            // A write in progress (.tmp) never matches; Windows' short-name matching could let one in.
            files = [.. Directory.GetFiles(full, SessionFileName.SearchPattern)
                .Where(f => f.EndsWith(SessionFileName.Suffix, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            diagnostics.Add(ImportDiagnostics.CaptureGroupUnreadable(full, e.Message));
            return null;
        }

        return new CaptureGroup(full, summary, files);
    }

    /// <summary>Selects the groups to read from a capture folder (§6.2).</summary>
    /// <param name="folder">The capture folder. One that doesn't exist selects nothing.</param>
    /// <param name="run">The CI run; null locally.</param>
    /// <param name="isOnHeadsLine">
    /// Whether a group captured at this commit (null: none recorded) is on HEAD's line of history.
    /// </param>
    /// <param name="diagnostics">Gets an XPD033 per unreadable group.</param>
    /// <returns>The selection.</returns>
    public static CaptureSelection Select(
        string folder, RunContext? run, Func<string?, bool> isOnHeadsLine, ICollection<Diagnostic> diagnostics)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(isOnHeadsLine);
        ArgumentNullException.ThrowIfNull(diagnostics);

        List<CaptureGroup> groups = [];
        foreach (DirectoryInfo entry in ResultFileSystem.List(new DirectoryInfo(folder)).OfType<DirectoryInfo>().OrderBy(d => d.FullName, StringComparer.Ordinal))
        {
            if (ResultFileSystem.MayEnter(entry) && IsGroup(entry.FullName) && Read(entry.FullName, diagnostics) is { } group)
                groups.Add(group);
        }

        return run is null
            ? new CaptureSelection(folder, CaptureSelectionMode.Latest, Chain(groups.Where(g => !g.IsEmpty), isOnHeadsLine), new Dictionary<SessionSkipReason, int>())
            : SelectForRun(folder, groups, run, isOnHeadsLine);
    }

    /// <summary>Why a group is not the run's (§6.2, rules 1–3); null when it is.</summary>
    /// <param name="summary">The group's summary.</param>
    /// <param name="run">The CI run.</param>
    /// <returns>The reason, or null.</returns>
    public static SessionSkipReason? Mismatch(CaptureSummaryHead summary, RunContext run)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(run);
        return !summary.HasRun ? SessionSkipReason.NoRunRecorded
            : summary.Run is not { } own ? SessionSkipReason.AnotherRun
            : SessionStoreReader.Mismatch(own.ToRunContext(), run);
    }

    private static CaptureSelection SelectForRun(
        string folder, List<CaptureGroup> groups, RunContext run, Func<string?, bool> isOnHeadsLine)
    {
        var counts = new Dictionary<SessionSkipReason, int>();
        List<CaptureGroup> matching = [];
        List<CaptureGroup> runless = [];
        bool seen = false;
        foreach (CaptureGroup group in groups)
        {
            SessionSkipReason? reason = Mismatch(group.Summary, run);
            seen |= reason is null;
            if (reason == SessionSkipReason.NoRunRecorded)
                runless.Add(group);
            else if (group.IsEmpty)
                continue;
            else if (reason is { } other)
                counts[other] = counts.GetValueOrDefault(other) + 1;
            else
                matching.Add(group);
        }

        // As Spec 022 §7.1: a run-less group is read only when no group says it is this run's
        // (an empty one says so too: this run's capture read nothing), and never in a re-run, where it could be any attempt's.
        if (!seen && run.RunAttempt is null or <= 1)
        {
            // An empty group may anchor: a step that read nothing this run must not bring in an
            // older run's group.
            CaptureGroup[] chain = [.. Chain(runless, isOnHeadsLine).Where(g => !g.IsEmpty)];
            return new CaptureSelection(folder, CaptureSelectionMode.Latest, chain, counts);
        }

        int left = runless.Count(g => !g.IsEmpty);
        if (left > 0)
            counts[SessionSkipReason.NoRunRecorded] = left;
        return new CaptureSelection(folder, CaptureSelectionMode.ThisRun, matching, counts);
    }

    // Spec 022 §7.2's chain, on groups: the newest anchors, and each that ended at most RunGap
    // before the chain's start so far joins.
    private static CaptureGroup[] Chain(IEnumerable<CaptureGroup> groups, Func<string?, bool> isOnHeadsLine)
    {
        List<CaptureGroup> waiting = [.. groups.Where(g => isOnHeadsLine(g.Summary.HeadCommit))];
        if (Newest(waiting) is not { } anchor)
            return [];

        List<CaptureGroup> chain = [anchor];
        waiting.Remove(anchor);
        DateTime floor = anchor.Summary.StartedAt;
        while (waiting.Find(g => g.Summary.EndedAt >= floor - SessionStoreReader.RunGap) is { } next)
        {
            chain.Add(next);
            waiting.Remove(next);
            floor = next.Summary.StartedAt < floor ? next.Summary.StartedAt : floor;
        }

        return [.. chain.OrderBy(g => g.Directory, StringComparer.Ordinal)];
    }

    /// <summary>The newest group by start, ties by path.</summary>
    internal static CaptureGroup? Newest(IEnumerable<CaptureGroup> groups) =>
        groups.OrderByDescending(g => g.Summary.StartedAt).ThenByDescending(g => g.Directory, StringComparer.Ordinal).FirstOrDefault();
}
