// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>Reads the static facts of one test file pair (Spec 003 §4).</summary>
public interface IStaticAnalyzer
{
    /// <summary>The languages this analyzer reads, as in <see cref="FileFacts.Language"/>.</summary>
    IReadOnlyList<string> Languages { get; }

    /// <summary>
    /// Reads both versions of one file. Pure and deterministic: no IO, no clock, no environment. A
    /// parse error is a not-analyzed side with a diagnostic, never an exception; an exception means
    /// a bug or cancellation.
    /// </summary>
    /// <param name="file">The file pair.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The file's facts.</returns>
    FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken);
}

/// <summary>
/// One changed file, both versions (§4, Spec 011 §5, §7.2). Spec 011 produces it; it may add fields,
/// not remove these.
/// </summary>
/// <param name="Path">The repo-relative path of the new version (of the old one for a deleted file).</param>
/// <param name="OldPath">The path before a rename.</param>
/// <param name="Status">How the file changed. It says which sides exist.</param>
/// <param name="Language">The language, as in <see cref="FileFacts.Language"/>.</param>
/// <param name="OldText">The old version's source; null for an added file or an omitted old side.</param>
/// <param name="NewText">The new version's source; null for a deleted file or an omitted new side.</param>
/// <param name="Omitted">Why some text wasn't loaded; null when every side that exists has its text.</param>
/// <param name="OmittedSides">
/// Which sides <paramref name="Omitted"/> applies to; null with <paramref name="Omitted"/> set is read
/// as <see cref="Facts.OmittedSides.Both"/>.
/// </param>
/// <param name="SameContent">Both sides exist and have the same blob (an exact rename).</param>
public sealed record SourceFilePair(
    string Path, string? OldPath, FileChangeStatus Status, string Language,
    string? OldText, string? NewText,
    ContentOmitted? Omitted = null, OmittedSides? OmittedSides = null, bool SameContent = false);

/// <summary>Why a side's text wasn't loaded (Spec 011 §7.2).</summary>
public enum ContentOmitted
{
    /// <summary>No later stage reads it (Spec 011 §7.1). Always both sides.</summary>
    NotNeeded,

    /// <summary>A NUL byte in the first 8 000 bytes, with no BOM (Spec 011 §7.4).</summary>
    Binary,

    /// <summary>The blob is over the per-file limit (Spec 011 §7.3).</summary>
    TooLarge,

    /// <summary>Past the change set's file cap (Spec 011 §7.3). Always both sides.</summary>
    FileCap,
}

/// <summary>Which sides of a <see cref="SourceFilePair"/> have no text (Spec 011 §7.2).</summary>
public enum OmittedSides
{
    /// <summary>The old side.</summary>
    Old,

    /// <summary>The new side.</summary>
    New,

    /// <summary>Every side that exists.</summary>
    Both,
}
