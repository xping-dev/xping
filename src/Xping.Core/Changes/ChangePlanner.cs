// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Changes;

/// <summary>A changed file before its text is read (Spec 011 §5, §6).</summary>
/// <param name="Path">The head path (the base path of a deleted file).</param>
/// <param name="OldPath">The base path of a rename; null otherwise.</param>
/// <param name="Status">How it changed; a copy is <see cref="FileChangeStatus.Added"/>.</param>
/// <param name="Language">From the head path (the base path of a deleted file), §6.4.</param>
/// <param name="Role">The stricter role of its sides (§6.4).</param>
/// <param name="OldBlobId">The base side's blob id; null when there is no base side.</param>
/// <param name="NewBlobId">
/// The head side's blob id; null when there is no head side, all zeros when the head is read from
/// the working tree.
/// </param>
public sealed record PlannedFile(
    string Path,
    string? OldPath,
    FileChangeStatus Status,
    string Language,
    FileRole Role,
    string? OldBlobId,
    string? NewBlobId)
{
    /// <summary>The head side is read from disk, not from a blob (§5, <c>WorkingTree</c> mode).</summary>
    public bool NewFromWorkingTree => NewBlobId is not null && ChangePlanner.IsZeroId(NewBlobId);
}

/// <summary>The files a raw diff lists, and the paths it had to drop (Spec 011 §5).</summary>
/// <param name="Files">The files, by path (ordinal).</param>
/// <param name="UnusablePaths">
/// Paths dropped because they can't be a repo path (XPD022), escaped for a message, in git's order.
/// </param>
public sealed record ChangePlan(IReadOnlyList<PlannedFile> Files, IReadOnlyList<string> UnusablePaths);

/// <summary>Turns raw diff entries into changed files, and loaded sides into pairs (Spec 011 §5–§7).</summary>
public static class ChangePlanner
{
    /// <summary>How many paths per reason XPD022 names.</summary>
    public const int SkippedPathsShown = 5;

    private const string AbsentMode = "000000";
    private const string SymlinkMode = "120000";
    private const string GitlinkMode = "160000";

    /// <summary>
    /// Maps raw entries to files (§5): statuses mapped, symlink and gitlink sides read as absent, mode
    /// changes dropped, renames across languages split, unusable paths dropped, roles from both sides
    /// (§6.4).
    /// </summary>
    /// <param name="entries">The raw diff.</param>
    /// <param name="options">The base side's classification options.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="FormatException">An entry has a status this diff never gives.</exception>
    public static ChangePlan Plan(IEnumerable<RawDiffEntry> entries, ClassificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(options);

        List<PlannedFile> files = [];
        List<string> unusable = [];
        foreach (RawDiffEntry entry in entries)
            PlanOne(entry, options, files, unusable);

        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new ChangePlan(files, unusable);
    }

    /// <summary>
    /// Adds <c>WorkingTree</c> mode's untracked files (§5): only those whose role is
    /// <see cref="FileRole.Test"/>, each <see cref="FileChangeStatus.Added"/> with its head read from
    /// disk, never paired with a deleted file as a rename. An untracked test at a path the diff lists
    /// as deleted (<c>git rm --cached</c>) is still on disk, so that file becomes
    /// <see cref="FileChangeStatus.Modified"/> rather than appearing twice. Paths that can't be a repo
    /// path are skipped without XPD022: their role can't be known, and untracked files only count
    /// as tests.
    /// </summary>
    /// <param name="plan">The plan of the tracked changes.</param>
    /// <param name="untracked">The paths <c>git ls-files --others --exclude-standard</c> lists.</param>
    /// <param name="options">The base side's classification options.</param>
    /// <param name="hashLength">The repo's object id length in hex digits (40, or 64 for SHA-256).</param>
    /// <returns>The plan with the untracked tests, by path.</returns>
    public static ChangePlan AddUntracked(ChangePlan plan, IEnumerable<RawPath> untracked, ClassificationOptions options, int hashLength)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(untracked);
        ArgumentNullException.ThrowIfNull(options);

        string zero = new('0', hashLength);
        List<PlannedFile> files = [.. plan.Files];
        foreach (RawPath raw in untracked)
        {
            if (raw.Text is not { } path || !RepoPaths.IsRepoRelative(path))
                continue;
            if (FileClassifier.Classify(path, options) != FileRole.Test)
                continue;

            int existing = files.FindIndex(f => string.Equals(f.Path, path, StringComparison.Ordinal));
            if (existing < 0)
            {
                files.Add(Planned(path, null, FileChangeStatus.Added, options, null, zero));
            }
            else if (files[existing] is { Status: FileChangeStatus.Deleted } deleted)
            {
                files[existing] = Planned(path, null, FileChangeStatus.Modified, options, deleted.OldBlobId, zero) with
                {
                    Role = deleted.Role,
                };
            }
        }

        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return plan with { Files = files };
    }

    /// <summary>
    /// The file with its head side read as absent (§5: a symlink on disk, or a file gone since the
    /// diff ran): a modified file becomes <see cref="FileChangeStatus.Deleted"/>, a renamed one a
    /// deletion at its old path, and an added one is dropped.
    /// </summary>
    /// <param name="file">A planned file with a head side.</param>
    /// <returns>The file without its head side, or null when nothing is left.</returns>
    public static PlannedFile? WithoutHead(PlannedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Status switch
        {
            FileChangeStatus.Modified => file with { Status = FileChangeStatus.Deleted, NewBlobId = null },
            FileChangeStatus.Renamed => file with
            {
                Path = file.OldPath!,
                OldPath = null,
                Status = FileChangeStatus.Deleted,
                Language = FileClassifier.LanguageOf(file.OldPath!),
                NewBlobId = null,
            },
            FileChangeStatus.Added => null,
            _ => file,
        };
    }

    /// <summary>
    /// Builds the changed file from its loaded sides (§7.2, §7.4). In <c>WorkingTree</c> mode a
    /// modified file whose head is unchanged is stat-dirty and dropped: its decoded text equals the
    /// base side's, or its working-tree blob id equals the base blob id (§5).
    /// </summary>
    /// <param name="file">The planned file.</param>
    /// <param name="old">The base side; null exactly when the file has none.</param>
    /// <param name="new">The head side; null exactly when the file has none.</param>
    /// <param name="workingTreeBlobId">
    /// The id <c>git hash-object</c> gives the head file on disk, when the head is read from the
    /// working tree; null otherwise or when unknown.
    /// </param>
    /// <returns>The changed file, or null when it is stat-dirty.</returns>
    /// <exception cref="ArgumentException">A side is given that the file doesn't have, or one it has is missing.</exception>
    public static ChangedFile? Complete(PlannedFile file, LoadedSide? old, LoadedSide? @new, string? workingTreeBlobId)
    {
        ArgumentNullException.ThrowIfNull(file);
        bool hasOld = file.Status != FileChangeStatus.Added;
        bool hasNew = file.Status != FileChangeStatus.Deleted;
        if (hasOld != (old is not null) || hasNew != (@new is not null))
            throw new ArgumentException($"The sides given don't match a {file.Status} file.", nameof(file));

        string? newId = file.NewFromWorkingTree ? workingTreeBlobId : file.NewBlobId;
        bool sameContent = hasOld && hasNew && newId is not null && file.OldBlobId is not null
            && string.Equals(file.OldBlobId, newId, StringComparison.OrdinalIgnoreCase);

        if (file.NewFromWorkingTree && file.Status == FileChangeStatus.Modified)
        {
            // A stat-dirty file: git can't tell it from a change without refreshing the index, which
            // Xping never writes.
            bool sameText = old?.Text is not null && @new?.Text is not null
                && string.Equals(old.Text, @new.Text, StringComparison.Ordinal);
            if (sameContent || sameText)
                return null;
        }

        (ContentOmitted? omitted, OmittedSides? sides) = Omission(old?.Omitted, @new?.Omitted);
        bool oldOmitted = sides is OmittedSides.Old or OmittedSides.Both;
        bool newOmitted = sides is OmittedSides.New or OmittedSides.Both;

        SourceFilePair pair = new(
            file.Path,
            file.OldPath,
            file.Status,
            file.Language,
            oldOmitted ? null : old?.Text,
            newOmitted ? null : @new?.Text,
            omitted,
            sides,
            sameContent);
        return new ChangedFile(pair, file.Role);
    }

    /// <summary>
    /// XPD022 (§11): one per command, the count and up to five paths per reason. Null when nothing
    /// was skipped.
    /// </summary>
    /// <param name="unusablePaths">Paths dropped because they can't be a repo path, escaped.</param>
    /// <param name="cappedProductionPaths">Production files past the file cap (§7.3).</param>
    /// <returns>The diagnostic, or null.</returns>
    public static Diagnostic? SkippedDiagnostic(IReadOnlyList<string> unusablePaths, IReadOnlyList<string> cappedProductionPaths)
    {
        ArgumentNullException.ThrowIfNull(unusablePaths);
        ArgumentNullException.ThrowIfNull(cappedProductionPaths);
        if (unusablePaths.Count == 0 && cappedProductionPaths.Count == 0)
            return null;

        List<string> parts = [];
        if (unusablePaths.Count > 0)
            parts.Add($"{Files(unusablePaths.Count)} can't be a repo path and {Were(unusablePaths.Count)} dropped: {Listed(unusablePaths)}");
        if (cappedProductionPaths.Count > 0)
        {
            parts.Add($"{Files(cappedProductionPaths.Count)} of production code {Were(cappedProductionPaths.Count)} past the file cap, "
                + $"so their classes under test are unknown: {Listed([.. cappedProductionPaths.Select(PathText.Escape)])}");
        }

        return DiagnosticCodes.Create(DiagnosticCodes.ChangedFilesSkipped, string.Join("; ", parts) + ".");
    }

    /// <summary>Whether a blob id is all zeros: an absent side, or a head side not in the index.</summary>
    /// <param name="blobId">A full blob id.</param>
    /// <returns>True when every character is <c>0</c>.</returns>
    public static bool IsZeroId(string blobId)
    {
        ArgumentNullException.ThrowIfNull(blobId);
        return blobId.Length > 0 && blobId.AsSpan().IndexOfAnyExcept('0') < 0;
    }

    private static void PlanOne(RawDiffEntry entry, ClassificationOptions options, List<PlannedFile> files, List<string> unusable)
    {
        if (entry.Status is not ('A' or 'M' or 'D' or 'R' or 'C' or 'T' or 'U'))
            throw new FormatException($"Raw diff status '{entry.Status}' is not one this diff gives.");

        bool oldExists = IsFile(entry.OldMode);
        bool newExists = IsFile(entry.NewMode);
        string? newId = newExists ? entry.NewBlobId : null;

        // An unmerged path's head is the working-tree file with its conflict markers (§5).
        if (entry.Status == 'U')
        {
            newExists = true;
            newId = new string('0', entry.OldBlobId.Length);
        }

        // A copy is an add (§5): its source still exists unchanged at head.
        RawPath? oldRaw = entry.Status == 'R' ? entry.OldPath : entry.Status == 'C' ? null : entry.Path;
        if (entry.Status == 'C')
            oldExists = false;

        if (oldExists && newExists && entry.Status != 'R' && newId is not null && !IsZeroId(newId)
            && string.Equals(entry.OldBlobId, newId, StringComparison.OrdinalIgnoreCase))
        {
            // A mode change only: nothing a rule reads changed.
            return;
        }

        string? oldPath = oldExists ? Usable(oldRaw!, unusable) : null;
        string? newPath = newExists ? Usable(entry.Path, unusable, alreadyReported: entry.Status != 'R' && oldExists && oldPath is null) : null;
        string? oldId = oldPath is null ? null : entry.OldBlobId;
        if (newPath is null)
            newId = null;

        if (oldPath is not null && newPath is not null && entry.Status == 'R')
        {
            // §5: SourceFilePair has one language, so a rename across languages is a delete and an add.
            if (string.Equals(FileClassifier.LanguageOf(oldPath), FileClassifier.LanguageOf(newPath), StringComparison.Ordinal))
            {
                files.Add(Planned(newPath, oldPath, FileChangeStatus.Renamed, options, oldId, newId));
                return;
            }

            files.Add(Planned(oldPath, null, FileChangeStatus.Deleted, options, oldId, null));
            files.Add(Planned(newPath, null, FileChangeStatus.Added, options, null, newId));
            return;
        }

        if (oldPath is not null && newPath is not null)
            files.Add(Planned(newPath, null, FileChangeStatus.Modified, options, oldId, newId));
        else if (oldPath is not null)
            files.Add(Planned(oldPath, null, FileChangeStatus.Deleted, options, oldId, null));
        else if (newPath is not null)
            files.Add(Planned(newPath, null, FileChangeStatus.Added, options, null, newId));
    }

    private static PlannedFile Planned(string path, string? oldPath, FileChangeStatus status, ClassificationOptions options, string? oldId, string? newId) =>
        new(path, oldPath, status, FileClassifier.LanguageOf(path), FileClassifier.Classify(path, oldPath, options), oldId, newId);

    // A symlink's blob is its target path and a gitlink is a commit: neither is source (§5).
    private static bool IsFile(string mode) => mode is not (AbsentMode or SymlinkMode or GitlinkMode);

    private static string? Usable(RawPath path, List<string> unusable, bool alreadyReported = false)
    {
        if (path.Text is not null && RepoPaths.IsRepoRelative(path.Text))
            return path.Text;
        if (!alreadyReported)
            unusable.Add(path.Display);
        return null;
    }

    // §7.4: one reason per file. NotNeeded and FileCap are whole-file decisions; when the sides
    // differ, Binary wins over TooLarge and covers both.
    private static (ContentOmitted? Omitted, OmittedSides? Sides) Omission(ContentOmitted? old, ContentOmitted? @new)
    {
        if (old is null && @new is null)
            return (null, null);
        foreach (ContentOmitted whole in (ReadOnlySpan<ContentOmitted>)[ContentOmitted.FileCap, ContentOmitted.NotNeeded])
        {
            if (old == whole || @new == whole)
                return (whole, OmittedSides.Both);
        }

        if (old is { } o && @new is { } n)
            return (o == n ? o : ContentOmitted.Binary, OmittedSides.Both);
        return old is { } only ? (only, OmittedSides.Old) : (@new, OmittedSides.New);
    }

    private static string Files(int count) => count == 1 ? "1 changed file" : $"{count} changed files";

    private static string Were(int count) => count == 1 ? "was" : "were";

    private static string Listed(IReadOnlyList<string> paths)
    {
        StringBuilder text = new();
        text.AppendJoin(", ", paths.Take(SkippedPathsShown));
        if (paths.Count > SkippedPathsShown)
            text.Append(", …");
        return text.ToString();
    }
}
