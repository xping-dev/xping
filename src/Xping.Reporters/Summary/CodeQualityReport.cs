// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Encodings.Web;
using System.Text.Json;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;

namespace Xping.Reporters.Summary;

/// <summary>
/// The GitLab Code Quality report (Spec 036 §6): one entry per finding of <c>findings[]</c> with a
/// location, in GitLab's documented format, so the MR widget shows each with file and line.
/// </summary>
public static class CodeQualityReport
{
    private static readonly JsonWriterOptions Options = new()
    {
        Indented = true,
        IndentCharacter = ' ',
        IndentSize = 2,

        // Not Environment.NewLine: the same result must give the same bytes on every OS.
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Writes the report of <paramref name="result"/>: UTF-8 without BOM, two-space indent, a final
    /// <c>\n</c>. Not for <c>outcome: error</c>: the caller writes no file then (§3).
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="stream">Where to write it. Left open.</param>
    public static void Write(CheckResult result, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(stream);

        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartArray();

            // Suppressed findings are handled, and GitLab has no state for them: only findings[].
            foreach (ReportedFinding finding in result.Findings)
            {
                if (finding.Locations.Count > 0)
                    WriteEntry(writer, finding, finding.Locations[0]);
            }

            writer.WriteEndArray();
        }

        stream.WriteByte((byte)'\n');
    }

    /// <summary>
    /// Writes <c>[]</c>: the base report of the MR widget, which compares the MR's report with the
    /// target branch's and shows nothing without one (§6.4).
    /// </summary>
    /// <param name="stream">Where to write it. Left open.</param>
    public static void WriteEmpty(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        stream.Write("[]\n"u8);
    }

    private static void WriteEntry(Utf8JsonWriter writer, ReportedFinding finding, FindingLocation location)
    {
        string description = CodeQualityText.Description(finding.RuleId, finding.Title, finding.Message);

        // Appended after Plain, so the URL keeps no word joiners. From the catalog, never the result.
        if (RuleCatalog.Find(finding.RuleId) is { } rule)
            description += " See " + RuleCatalog.HelpUri(rule).AbsoluteUri + ".";

        writer.WriteStartObject();
        writer.WriteString("description", description);
        writer.WriteString("check_name", finding.RuleId);
        writer.WriteString("fingerprint", finding.Id);
        writer.WriteString("severity", Severity(finding.Level));

        // A base line number means nothing in head's file: line 1 of the file as head names it.
        (string path, int line) = location.Side == LocationSide.Head
            ? (location.Path, location.Span?.Line ?? 1)
            : (location.HeadPath ?? location.Path, 1);

        writer.WriteStartObject("location");
        writer.WriteString("path", path);
        writer.WriteStartObject("lines");
        writer.WriteNumber("begin", line);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    // `critical` sorts a blocking finding first; `blocker` would read as "blocks the merge", which
    // the exit code decides (§6.2).
    private static string Severity(PolicyLevel level) => level switch
    {
        PolicyLevel.Block => "critical",
        PolicyLevel.Warn => "minor",
        _ => "info",
    };
}
