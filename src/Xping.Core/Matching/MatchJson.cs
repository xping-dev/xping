// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Matching;

/// <summary>
/// Writes <c>pairs.json</c> (Spec 027 §7.2): what the matcher and the class-under-test flag decided,
/// for labelling and for tuning Spec 017's thresholds. Internal to Xping's study tooling: versioned
/// by <c>pairsVersion</c>, changed freely, no reader.
/// </summary>
public static class MatchJson
{
    /// <summary>The <c>pairsVersion</c> this build writes.</summary>
    public const int CurrentVersion = 1;

    private static readonly JsonWriterOptions Options = new()
    {
        Indented = true,
        IndentCharacter = ' ',
        IndentSize = 2,

        // Not Environment.NewLine: the same tuple must give the same bytes on every OS.
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Writes the pairs: fixed property order, two-space indent, <c>\n</c> line ends and a trailing
    /// newline, absent instead of null, empty arrays and <c>false</c> written.
    /// </summary>
    /// <param name="match">The matcher's result: its candidates and diagnostics are written.</param>
    /// <param name="changes">
    /// The changes to write in place of <see cref="TestMatch.Changes"/>: the same, with the
    /// class-under-test flag set (Spec 018 §5.5).
    /// </param>
    /// <param name="stream">Where to write. Left open.</param>
    public static void Write(TestMatch match, IReadOnlyList<TestChange> changes, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(stream);

        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartObject();
            writer.WriteNumber("pairsVersion", CurrentVersion);

            writer.WriteStartArray("changes");
            foreach (TestChange change in changes)
                WriteChange(writer, change);
            writer.WriteEndArray();

            writer.WriteStartArray("candidates");
            foreach (PairingCandidate candidate in match.Candidates)
                WriteCandidate(writer, candidate);
            writer.WriteEndArray();

            writer.WriteStartArray("diagnostics");
            foreach (Diagnostic diagnostic in match.Diagnostics)
                WriteDiagnostic(writer, diagnostic);
            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        stream.WriteByte((byte)'\n');
    }

    private static void WriteChange(Utf8JsonWriter writer, TestChange change)
    {
        writer.WriteStartObject();
        writer.WriteString("kind", Name(change.Kind));
        writer.WriteBoolean("isPrimary", change.IsPrimary);
        if (change.Old is { } old)
            WriteTest(writer, "old", old);
        if (change.New is { } @new)
            WriteTest(writer, "new", @new);
        if (change.PairedBy is { } pairedBy)
            writer.WriteString("pairedBy", Name(pairedBy));
        if (change.Score is { } score)
            WriteDouble(writer, "score", score);

        writer.WriteStartArray("ambiguousWith");
        foreach (TestVersion version in change.AmbiguousWith)
            WriteTest(writer, null, version);
        writer.WriteEndArray();

        if (change.ClassUnderTest is { } classUnderTest)
        {
            writer.WriteStartObject("classUnderTest");
            writer.WriteString("type", classUnderTest.Type);
            if (classUnderTest.Changed is { } changed)
                writer.WriteBoolean("changed", changed);
            writer.WriteStartArray("paths");
            foreach (string path in classUnderTest.Paths)
                writer.WriteStringValue(path);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteCandidate(Utf8JsonWriter writer, PairingCandidate candidate)
    {
        writer.WriteStartObject();
        WriteTest(writer, "old", candidate.Old);
        WriteTest(writer, "new", candidate.New);
        writer.WriteString("measure", Name(candidate.Measure));
        WriteDouble(writer, "score", candidate.Score);
        WriteDouble(writer, "runnerUp", candidate.RunnerUp);
        writer.WriteString("outcome", Name(candidate.Outcome));
        writer.WriteEndObject();
    }

    private static void WriteTest(Utf8JsonWriter writer, string? name, TestVersion version)
    {
        if (name is null)
            writer.WriteStartObject();
        else
            writer.WriteStartObject(name);
        writer.WriteString("path", version.Path);
        writer.WriteString("name", version.Test.Name);
        Span span = version.Test.Span;
        writer.WriteStartObject("span");
        writer.WriteNumber("line", span.Line);
        writer.WriteNumber("column", span.Column);
        writer.WriteNumber("endLine", span.EndLine);
        writer.WriteNumber("endColumn", span.EndColumn);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    // As Spec 007 §4.2 writes a check result's diagnostics.
    private static void WriteDiagnostic(Utf8JsonWriter writer, Diagnostic diagnostic)
    {
        writer.WriteStartObject();
        writer.WriteString("code", diagnostic.Code);
        writer.WriteString("severity", Name(diagnostic.Severity));
        writer.WriteString("message", diagnostic.Message);
        if (diagnostic.File is { } file)
            writer.WriteString("file", file);
        if (diagnostic.Line is { } line)
            writer.WriteNumber("line", line);
        if (diagnostic.Column is { } column)
            writer.WriteNumber("column", column);
        writer.WriteEndObject();
    }

    // The shortest round-trip form, with ".0" added when it has neither a fraction nor an exponent,
    // so a reader can tell a double from an integer (Spec 007 §4.2).
    private static void WriteDouble(Utf8JsonWriter writer, string name, double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        writer.WritePropertyName(name);
        writer.WriteRawValue(text.AsSpan().IndexOfAny('.', 'e', 'E') >= 0 ? text : text + ".0");
    }

    private static string Name<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
