// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Xping.Core.Diagnostics;
using Xping.Evidence.Sessions;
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
    /// XPD033: a file in a session store can't be read (Spec 022 §7). A warning: a damaged file in a
    /// cache the SDK manages must not block a check.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="reason">Why, as a sentence.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic StoredSessionUnreadable(string path, string reason) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionUnreadable,
            "A stored session was skipped: " + reason + " The rest of the store is read.",
            path);

    /// <summary>
    /// XPD033: a store's sessions directory can't be listed (Spec 022 §7), so nothing in it is read.
    /// </summary>
    /// <param name="directory">The sessions directory.</param>
    /// <param name="reason">Why, as the error's message.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic SessionsDirectoryUnlistable(string directory, string reason) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionUnreadable,
            "The session store was skipped: its sessions directory can't be listed: " + reason + " No stored session is read.",
            directory);

    /// <summary>XPD034: CI selection left sessions of a store out (Spec 022 §7.1).</summary>
    /// <param name="store">The sessions directory.</param>
    /// <param name="counts">How many sessions were left out, per reason.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic StoredSessionsNotSelected(string store, IReadOnlyDictionary<SessionSkipReason, int> counts)
    {
        ArgumentNullException.ThrowIfNull(counts);

        int total = counts.Values.Sum();
        return DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionsNotSelected,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{total} stored {(total == 1 ? "session was" : "sessions were")} not read as this run's: {Reasons(counts)}. To read a session anyway, pass its file with --results; files are read without selection."),
            store);
    }

    /// <summary>
    /// XPD033: a capture group can't be read (Spec 080 §6.4): its summary is unreadable or of a newer
    /// major. A warning, as for a store: <c>capture</c> wrote it, and it must not fail the check.
    /// </summary>
    /// <param name="group">The group's folder.</param>
    /// <param name="reason">Why, as a sentence.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic CaptureGroupUnreadable(string group, string reason) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionUnreadable, "A capture group was skipped: " + reason, group);

    /// <summary>XPD033: one session file of a capture group can't be read (Spec 080 §6.4).</summary>
    /// <param name="path">The file.</param>
    /// <param name="reason">Why, as a sentence.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic CaptureSessionUnreadable(string path, string reason) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionUnreadable,
            "A capture group's session was skipped: " + reason + " The rest of the group is read.",
            path);

    /// <summary>XPD034: CI selection left groups of the capture folder out (Spec 080 §6.2).</summary>
    /// <param name="folder">The capture folder.</param>
    /// <param name="counts">How many groups were left out, per reason.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic CaptureGroupsNotSelected(string folder, IReadOnlyDictionary<SessionSkipReason, int> counts)
    {
        ArgumentNullException.ThrowIfNull(counts);

        int total = counts.Values.Sum();
        return DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionsNotSelected,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{total} {(total == 1 ? "group" : "groups")} in the capture folder {(total == 1 ? "was" : "were")} not read as this run's: {Reasons(counts)}. To read a group anyway, pass its folder with --results."),
            folder);
    }

    /// <summary>
    /// XPD035: no group in the capture folder records this CI run, so the latest ones without a run
    /// were read by time (Spec 080 §6.2).
    /// </summary>
    /// <param name="folder">The capture folder.</param>
    /// <param name="count">How many groups were read.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic CaptureGroupsSelectedByTime(string folder, int count) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionsSelectedByTime,
            string.Create(
                CultureInfo.InvariantCulture,
                $"No group in the capture folder records this CI run, so the latest {count} {(count == 1 ? "group" : "groups")} without a run {(count == 1 ? "was" : "were")} read by time. They may include an older run. A capture step that ran without the CI variables (in a container, say) writes such groups."),
            folder);

    /// <summary>
    /// XPD070: in CI with no <c>--results</c>, this run's capture groups were read instead of config
    /// <c>results</c> or the session store (Spec 080 §6.3).
    /// </summary>
    /// <param name="patterns">The config patterns not read; empty when it was the store.</param>
    /// <param name="store">The store not read; null when there is none.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic ResultsFromCaptureOnly(IReadOnlyList<string> patterns, string? store)
    {
        ArgumentNullException.ThrowIfNull(patterns);

        string notRead = patterns.Count > 0
            ? $"config results ({string.Join(", ", patterns.Select(p => $"'{p}'"))})"
            : $"the session store ({store})";
        return DiagnosticCodes.Create(
            DiagnosticCodes.ResultsFromCaptureOnly,
            $"This run's capture groups were read, so {notRead} was not. Wrap every test step in xping capture, or pass --results.");
    }

    private static string Reasons(IReadOnlyDictionary<SessionSkipReason, int> counts)
    {
        return string.Join(
            ", ",
            counts.Where(c => c.Value > 0)
                .OrderBy(c => c.Key)
                .Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Value} {Wording(c.Key)}")));

        static string Wording(SessionSkipReason reason) => reason switch
        {
            SessionSkipReason.NoRunRecorded => "no run recorded",
            SessionSkipReason.AnotherRun => "another run",
            SessionSkipReason.LaterAttempt => "a later attempt",
            SessionSkipReason.AttemptNotRecorded => "attempt not recorded",
            _ => "superseded by a newer attempt",
        };
    }

    /// <summary>
    /// XPD035: no stored session records this CI run, so the latest run of sessions without one was
    /// read by time (Spec 022 §7.1).
    /// </summary>
    /// <param name="store">The sessions directory.</param>
    /// <param name="count">How many sessions were read.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic StoredSessionsSelectedByTime(string store, int count) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.StoredSessionsSelectedByTime,
            string.Create(
                CultureInfo.InvariantCulture,
                $"No stored session records this CI run, so the latest {count} {(count == 1 ? "session" : "sessions")} without a run {(count == 1 ? "was" : "were")} read by time. They may include an older run. A test step that ran without the CI variables (in a container, say) writes such sessions."),
            store);

    /// <summary>
    /// XPD036: a result glob or config pattern matched no file (Spec 023 §4.2). A warning: a test step
    /// that produced nothing is common in CI, and the command reports that it has no results.
    /// </summary>
    /// <param name="pattern">The pattern as given.</param>
    /// <param name="directory">The directory it was matched in.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic ResultPatternMatchedNothing(string pattern, string directory) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.ResultPatternMatchedNothing,
            $"The results pattern '{pattern}' matched no file in {directory}.");

    /// <summary>
    /// XPD037: files a glob or a directory walk found that no importer reads were skipped (Spec 023
    /// §4.3). One per pattern.
    /// </summary>
    /// <param name="pattern">The pattern as given.</param>
    /// <param name="paths">The skipped files, in file order.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic ResultFilesNotRecognized(string pattern, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        string named = string.Join(", ", paths.Take(NamedTests));
        string more = paths.Count > NamedTests
            ? string.Create(CultureInfo.InvariantCulture, $" and {paths.Count - NamedTests} more")
            : string.Empty;

        return DiagnosticCodes.Create(
            DiagnosticCodes.ResultFilesNotRecognized,
            string.Create(
                CultureInfo.InvariantCulture,
                $"The results pattern '{pattern}' found {paths.Count} {(paths.Count == 1 ? "file" : "files")} that no importer reads (not JUnit XML, TRX or an Xping session), skipped: {named}{more}."));
    }

    /// <summary>
    /// XPD041: a file a glob or a walk found can't be read, or a walked file can't be imported
    /// (Spec 023 §4.3). A warning: the rest is read.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="reason">Why, as a sentence or an import diagnostic's message.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic ResultFileSkipped(string path, string reason) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.ResultFileSkipped,
            "A results file was skipped: " + reason + " The other files are read.",
            path);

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
