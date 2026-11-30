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
/// One changed test file, both versions (§4). Spec 011 produces it; it may add fields, not remove these.
/// </summary>
/// <param name="Path">The repo-relative path of the new version (of the old one for a deleted file).</param>
/// <param name="OldPath">The path before a rename or copy.</param>
/// <param name="Status">How the file changed.</param>
/// <param name="Language">The language, as in <see cref="FileFacts.Language"/>.</param>
/// <param name="OldText">The old version's source; null for an added file.</param>
/// <param name="NewText">The new version's source; null for a deleted file.</param>
public sealed record SourceFilePair(
    string Path, string? OldPath, FileChangeStatus Status, string Language,
    string? OldText, string? NewText);
