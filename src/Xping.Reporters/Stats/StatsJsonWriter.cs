// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using Xping.Core.Results;
using Xping.Core.Stats;
using Xping.Reporters.Json;

namespace Xping.Reporters.Stats;

/// <summary>
/// <c>xping stats --format json</c> (Spec 083 §4.5), as <c>schema/stats.schema.json</c> describes it.
/// Hand-written: fixed property order, no timestamp of the call, so the same history gives the same bytes.
/// </summary>
public static class StatsJsonWriter
{
    /// <summary>
    /// Writes <paramref name="report"/> to <paramref name="stream"/>: UTF-8 without BOM, two-space
    /// indent, <c>\n</c> line ends and a final <c>\n</c>.
    /// </summary>
    /// <param name="report">The totals.</param>
    /// <param name="producer">The CLI.</param>
    /// <param name="stream">Where to write. Left open.</param>
    public static void Write(StatsReport report, ProducerInfo producer, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(stream);

        using (var writer = new Utf8JsonWriter(stream, LogSafeJson.Options))
            WriteReport(writer, report, producer);

        stream.WriteByte((byte)'\n');
    }

    private static void WriteReport(Utf8JsonWriter writer, StatsReport report, ProducerInfo producer)
    {
        writer.WriteStartObject();
        writer.WriteString("schemaVersion", StatsReport.CurrentSchemaVersion);

        writer.WriteStartObject("producer");
        writer.WriteString("name", producer.Name);
        writer.WriteString("version", producer.Version);
        writer.WriteEndObject();

        writer.WriteStartObject("history");
        Date(writer, "firstRun", report.FirstRun);
        Date(writer, "lastRun", report.LastRun);
        Date(writer, "lastCompaction", report.LastCompaction);
        writer.WriteEndObject();

        writer.WriteNumber("runs", report.Runs);

        writer.WriteStartObject("testResults");
        writer.WriteNumber("total", report.TestResults);
        writer.WriteNumber("flaky", report.FlakyResults);
        writer.WriteNumber("failed", report.FailedResults);
        writer.WriteEndObject();

        writer.WriteNumber("tests", report.Tests);
        writer.WriteNumber("environments", report.Environments);

        writer.WriteStartObject("changes");
        writer.WriteNumber("analyzed", report.ChangesAnalyzed);
        writer.WriteNumber("withFindings", report.ChangesWithFindings);
        Date(writer, "first", report.FirstChange);
        Date(writer, "last", report.LastChange);
        writer.WriteEndObject();

        writer.WriteStartArray("findings");
        foreach (RuleFindingCount finding in report.Findings.OrderBy(f => f.RuleId, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("ruleId", finding.RuleId);
            writer.WriteNumber("count", finding.Count);
            writer.WriteNumber("suppressed", finding.Suppressed);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteNumber("skippedFiles", report.SkippedFiles);
        writer.WriteEndObject();
    }

    // Absent, never null, when there is nothing to date (§4.5).
    private static void Date(Utf8JsonWriter writer, string name, DateOnly? date)
    {
        if (date is { } value)
            writer.WriteString(name, value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}
