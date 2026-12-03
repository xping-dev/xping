// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Xping.Core.Diagnostics;
using Xping.Session;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Serialization;

namespace Xping.Evidence;

/// <summary>The diagnostics importers report (Spec 001 §7, §8; Spec 002 §9), with one wording each.</summary>
public static class ImportDiagnostics
{
    private const int NamedTests = 5;

    /// <summary>XPD001: no importer reads the file (auto-detection found none).</summary>
    /// <param name="path">The file.</param>
    /// <returns>The diagnostic.</returns>
    /// <remarks>An importer called on a file it doesn't read reports <see cref="WrongRoot"/> instead.</remarks>
    public static Diagnostic FormatUnknown(string path) =>
        DiagnosticCodes.Create(DiagnosticCodes.InputFormatUnknown, "No importer can read this file: it is not JUnit XML, TRX or an Xping session.", path);

    /// <summary>
    /// XPD001: an importer was called on a file whose root element it doesn't read. Not
    /// <see cref="FormatUnknown"/>, which would say no importer reads it.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="expected">The roots this importer reads, e.g. <c>testsuites or testsuite</c>.</param>
    /// <param name="found">The file's root element.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic WrongRoot(string path, string expected, string found) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.InputFormatUnknown,
            $"The file's root is {found}; this importer reads {expected}.",
            path);

    /// <summary>XPD002: the file is malformed, truncated or can't be opened.</summary>
    /// <param name="path">The file.</param>
    /// <param name="reason">What was wrong.</param>
    /// <param name="line">The line, when known.</param>
    /// <param name="column">The column on <paramref name="line"/>, when known.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic Unreadable(string path, string reason, int? line = null, int? column = null) =>
        DiagnosticCodes.Create(DiagnosticCodes.InputUnreadable, "The file can't be read: " + reason, path, line, column);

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

    /// <summary>
    /// XPD004: one testcase of a result file was left out. Counts testcases, not executions, since
    /// one testcase can expand into several attempts.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="index">The testcase's position among the file's testcases, from 0.</param>
    /// <param name="reason">Why.</param>
    /// <param name="line">The line, when known.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic TestcaseSkipped(string path, int index, string reason, int? line = null) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.ExecutionSkipped,
            string.Create(CultureInfo.InvariantCulture, $"Testcase {index} was skipped: {reason}"),
            path,
            line);

    /// <summary>
    /// XPD004: one TRX result was left out. Counts result elements in document order, parents and
    /// result kinds that are not read included.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="index">The result's position among the file's result elements, from 0.</param>
    /// <param name="reason">Why.</param>
    /// <param name="line">The line, when known.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic ResultSkipped(string path, int index, string reason, int? line = null) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.ExecutionSkipped,
            string.Create(CultureInfo.InvariantCulture, $"Result {index} was skipped: {reason}"),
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
    /// XPD005: the tests in one file that have no fingerprint and are keyed by name (Spec 002 §9).
    /// One per file, not per test: a suite without fingerprints would otherwise print thousands of
    /// lines.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="sessions">The sessions imported from it.</param>
    /// <returns>The diagnostic, or <see langword="null"/> when every test has a fingerprint.</returns>
    public static Diagnostic? TestsWithoutFingerprint(string path, IEnumerable<TestSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        // Tests, not executions: retries and cases of one method count once.
        string[] runNames =
        [
            .. sessions
                .SelectMany(s => s.Executions)
                .Where(e => e.Identity.Fingerprint is null)
                .Select(e => IdentityKeys.RunName(e.Identity.FullyQualifiedName, e.Identity.ConcreteClass))
                .Distinct(StringComparer.Ordinal),
        ];

        if (runNames.Length == 0)
            return null;

        string named = string.Join(", ", runNames.Take(NamedTests));
        string more = runNames.Length > NamedTests
            ? string.Create(CultureInfo.InvariantCulture, $" and {runNames.Length - NamedTests} more")
            : string.Empty;

        return DiagnosticCodes.Create(
            DiagnosticCodes.TestsWithoutFingerprint,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{runNames.Length} {(runNames.Length == 1 ? "test has" : "tests have")} no fingerprint and {(runNames.Length == 1 ? "is" : "are")} keyed by name, so a rename starts a new history: {named}{more}."),
            path);
    }

    /// <summary>XPD006 for one method the session builder demoted or marked indistinct (Spec 002 §7, §9).</summary>
    /// <param name="path">The file.</param>
    /// <param name="note">The builder's note (<see cref="TestSessionBuilder.IdentityNotes"/>).</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic CaseIdUnsafe(string path, IdentityNote note)
    {
        ArgumentNullException.ThrowIfNull(note);

        string why = note.Reason switch
        {
            IdentityNoteReason.Truncated => "a case's display name is cut short",
            IdentityNoteReason.TypeNameOnly => "a case's argument shows only its type name",
            IdentityNoteReason.Unparsable => "a case's argument list doesn't balance",
            IdentityNoteReason.Collision => "two cases print alike",
            _ => "two tests print alike and have no case to tell them apart",
        };
        string outcome = note.Reason == IdentityNoteReason.Indistinct
            ? "Their results are kept out of history."
            : "All its cases share one history.";
        string example = note.ExampleDisplayName is { } displayName ? $" Example: {displayName}" : string.Empty;

        return DiagnosticCodes.Create(
            DiagnosticCodes.CaseIdUnsafe,
            $"{note.RunName}: {why} ({JsonNamingPolicy.CamelCase.ConvertName(note.Reason.ToString())}). {outcome}{example}",
            path);
    }

    /// <summary>XPD006 for each note, in order.</summary>
    /// <param name="path">The file.</param>
    /// <param name="notes">The builder's notes.</param>
    /// <returns>One diagnostic per note.</returns>
    public static IReadOnlyList<Diagnostic> CaseIdUnsafe(string path, IEnumerable<IdentityNote> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);

        return [.. notes.Select(n => CaseIdUnsafe(path, n))];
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
        XmlException e => Unreadable(path, e.Message, e.LineNumber > 0 ? e.LineNumber : null, e.LinePosition > 0 ? e.LinePosition : null),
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
