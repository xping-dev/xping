// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules;

/// <summary>The types one changed production file declares (Spec 018 §5.2).</summary>
/// <param name="Path">The file's <c>ChangedFile.File.Path</c>: the head path, the base path for a deleted file.</param>
/// <param name="Language">The file's language.</param>
/// <param name="Types">The simple names declared on either side, ordinal and distinct.</param>
/// <param name="Complete">
/// False when a side that exists wasn't read: no text, no reader for the language, or the reader threw.
/// </param>
public sealed record ProductionTypes(string Path, string Language, IReadOnlyList<string> Types, bool Complete);

/// <summary>Reads the declared types of a change set's production files (Spec 018 §5.2).</summary>
public static class DeclaredTypes
{
    /// <summary>
    /// Lists every <see cref="FileRole.Production"/> file in path order with the types its sides
    /// declare, except a rename whose two sides are the same text. A reader exception makes that
    /// side unread with one XPD031 for the file; cancellation of <paramref name="cancellationToken"/>
    /// propagates.
    /// </summary>
    /// <param name="files">The change set's files.</param>
    /// <param name="readers">The declared-type readers; the first that reads a language is used.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The production files and the XPD031 diagnostics, in path order.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static (IReadOnlyList<ProductionTypes> Files, IReadOnlyList<Diagnostic> Diagnostics) Read(
        IReadOnlyList<ChangedFile> files, IReadOnlyList<IDeclaredTypeReader> readers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(readers);

        List<ProductionTypes> result = [];
        List<Diagnostic> diagnostics = [];
        foreach (SourceFilePair file in files
            .Where(f => f.Role == FileRole.Production)
            .Select(f => f.File)
            .OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsPureMove(file))
                continue;

            IDeclaredTypeReader? reader = readers.FirstOrDefault(
                r => r.Languages.Contains(file.Language, StringComparer.Ordinal));
            if (reader is null)
            {
                // A language with no reader yet must give null, never a false "not changed" (§5.2).
                result.Add(new ProductionTypes(file.Path, file.Language, [], Complete: false));
                continue;
            }

            SortedSet<string> types = new(StringComparer.Ordinal);
            bool complete = true;
            Type? failure = null;
            if (file.Status != FileChangeStatus.Added)
                ReadSide(file.OldText);
            if (file.Status != FileChangeStatus.Deleted)
                ReadSide(file.NewText);

            if (failure is not null)
            {
                // The type only, not the message: it may quote the file, and this reaches the PR comment.
                diagnostics.Add(DiagnosticCodes.Create(
                    DiagnosticCodes.DeclaredTypesFailed,
                    $"Couldn't read the types {file.Path} declares ({failure.Name}); the class-under-test flag of {file.Language} tests may be unknown.",
                    file.Path));
            }

            result.Add(new ProductionTypes(file.Path, file.Language, [.. types], complete));

            void ReadSide(string? text)
            {
                if (text is null)
                {
                    complete = false;
                    return;
                }

                try
                {
                    IReadOnlyList<string> names = reader.Read(text, cancellationToken)
                        ?? throw new InvalidOperationException("The reader returned no list.");
                    types.UnionWith(names.Where(n => !string.IsNullOrEmpty(n)));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
#pragma warning disable CA1031 // Isolation is the point: one bad file must not stop the check (§5.2).
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    complete = false;
                    failure ??= ex.GetType();
                }
            }
        }

        return (result, diagnostics);
    }

    // A pure move is no edit (§5.2). FileChangeStatus has no copy, so a rename is the only move.
    private static bool IsPureMove(SourceFilePair file) =>
        file.Status == FileChangeStatus.Renamed
        && (file.SameContent
            || (file.OldText is not null && string.Equals(file.OldText, file.NewText, StringComparison.Ordinal)));
}
