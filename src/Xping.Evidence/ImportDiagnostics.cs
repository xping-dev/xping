// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Xping.Core.Diagnostics;
using Xping.Session;
using Xping.Session.Serialization;

namespace Xping.Evidence;

/// <summary>The diagnostics importers report (Spec 001 §7, §8), with one wording each.</summary>
public static class ImportDiagnostics
{
    /// <summary>XPD001: no importer reads the file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic FormatUnknown(string path) =>
        DiagnosticCodes.Create(DiagnosticCodes.InputFormatUnknown, "No importer can read this file: it is not JUnit XML, TRX or an Xping session.", path);

    /// <summary>XPD002: the file is malformed, truncated or can't be opened.</summary>
    /// <param name="path">The file.</param>
    /// <param name="reason">What was wrong.</param>
    /// <param name="line">The line, when known.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic Unreadable(string path, string reason, int? line = null) =>
        DiagnosticCodes.Create(DiagnosticCodes.InputUnreadable, "The file can't be read: " + reason, path, line);

    /// <summary>XPD003: the file's major schema version is newer than this Xping.</summary>
    /// <param name="path">The file.</param>
    /// <param name="version">The version the file declared.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic SchemaVersionUnsupported(string path, string? version) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.SchemaVersionUnsupported,
            string.Create(
                CultureInfo.InvariantCulture,
                $"The file is session schema {version ?? "(unknown)"}; this Xping reads {SessionSchema.Current}. Upgrade Xping."),
            path);

    /// <summary>XPD004: one execution was left out.</summary>
    /// <param name="path">The file.</param>
    /// <param name="index">The execution's position in the file, from 0.</param>
    /// <param name="reason">Why.</param>
    /// <param name="line">The line, when known.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic ExecutionSkipped(string path, int index, string reason, int? line = null) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.ExecutionSkipped,
            string.Create(CultureInfo.InvariantCulture, $"Execution {index} was skipped: {reason}"),
            path,
            line);

    /// <summary>XPD004 for each execution <see cref="SessionDocument.Read"/> left out.</summary>
    /// <param name="path">The file.</param>
    /// <param name="result">What the read returned.</param>
    /// <returns>One diagnostic per skipped execution, in file order.</returns>
    public static IReadOnlyList<Diagnostic> Skipped(string path, SessionReadResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return [.. result.Skipped.OrderBy(s => s.Index).Select(s => ExecutionSkipped(path, s.Index, s.Reason))];
    }

    /// <summary>
    /// Maps an exception from reading or parsing an input to its diagnostic, so an importer never
    /// lets a bad file escape as an exception.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="exception">What was thrown.</param>
    /// <returns>
    /// The diagnostic, or <see langword="null"/> when the exception is not about the input (a bug or
    /// a cancellation), which the importer rethrows.
    /// </returns>
    /// <remarks>
    /// A wrapper (<see cref="InvalidOperationException"/> from <c>XmlSerializer</c>,
    /// <see cref="AggregateException"/>) is looked through to the exception it wraps. A path the file
    /// APIs refuse (empty, invalid) is an unreadable input too.
    /// </remarks>
    public static Diagnostic? FromException(string path, Exception exception) => exception switch
    {
        UnsupportedSchemaVersionException e => SchemaVersionUnsupported(path, e.Version),
        JsonException e => Unreadable(path, e.Message, e.LineNumber is { } line ? checked((int)line) + 1 : null),
        XmlException e => Unreadable(path, e.Message, e.LineNumber > 0 ? e.LineNumber : null),
        InvalidDataException e => Unreadable(path, e.Message),
        DecoderFallbackException e => Unreadable(path, e.Message),
        FileNotFoundException or DirectoryNotFoundException => Unreadable(path, "it doesn't exist."),
        UnauthorizedAccessException when Directory.Exists(path) => Unreadable(path, "it is a directory, not a file."),
        UnauthorizedAccessException => Unreadable(path, "access was denied."),
        IOException e => Unreadable(path, e.Message),
        ArgumentException or NotSupportedException when !IsValidPath(path) => Unreadable(path, "it is not a valid file path."),
        AggregateException { InnerExceptions.Count: 1 } e => FromException(path, e.InnerExceptions[0]),
        InvalidOperationException { InnerException: { } inner } => FromException(path, inner),
        _ => null,
    };

    private static bool IsValidPath(string path) =>
        !string.IsNullOrWhiteSpace(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
}
