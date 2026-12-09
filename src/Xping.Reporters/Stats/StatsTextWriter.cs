// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Statistics;
using Xping.Core.Stats;

namespace Xping.Reporters.Stats;

/// <summary>
/// <c>xping stats</c> as text (Spec 083 §4.5): numbers, dates, rule IDs and titles from this CLI's
/// own catalog, and fixed words. Nothing read from history is printed but numbers and rule IDs.
/// </summary>
public static class StatsTextWriter
{
    private const int LabelWidth = 14;
    private const string Footer = "Totals only: no repository, branch, test, file or user names. Nothing was sent anywhere.";

    /// <summary>Writes <paramref name="report"/> to <paramref name="writer"/>, with <c>\n</c> line ends.</summary>
    /// <param name="report">The totals.</param>
    /// <param name="producer">The CLI, named in the last line.</param>
    /// <param name="writer">Where to write.</param>
    public static void Write(StatsReport report, ProducerInfo producer, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(writer);

        Line(writer, "History", HistoryLine(report));
        Line(writer, "Runs", Number(report.Runs) + " recorded");
        Line(writer, "Test results", TestResultsLine(report));
        Line(writer, "Tests", $"{Number(report.Tests)} in {Count(report.Environments, "environment")}");
        Line(writer, "Changes", ChangesLine(report));
        if (report.SkippedFiles > 0)
            Line(writer, "Skipped", $"{Count(report.SkippedFiles, "unreadable history file")} (warnings on stderr)");

        if (report.ChangesAnalyzed > 0)
        {
            writer.Write('\n');
            WriteFindings(writer, report.Findings);
        }

        writer.Write('\n');
        writer.Write($"{producer.Name} {producer.Version}. {Footer}\n");
    }

    private static string HistoryLine(StatsReport report)
    {
        string span = report.FirstRun is { } first && report.LastRun is { } last
            ? $"{Date(first)} to {Date(last)}"
            : "no runs recorded yet";
        return report.LastCompaction is { } compacted ? $"{span}, last compacted {Date(compacted)}" : span;
    }

    private static string TestResultsLine(StatsReport report)
    {
        if (report.TestResults == 0)
            return "0";

        // Spec 025's first-attempt measure: a flaky result failed its first attempt too.
        double rate = Math.Min(1, (double)(report.FlakyResults + report.FailedResults) / report.TestResults);
        return $"{Number(report.TestResults)}: {Number(report.FlakyResults)} flaky, {Number(report.FailedResults)} failed "
            + $"({RateText.Percent(rate)} failed first time)";
    }

    private static string ChangesLine(StatsReport report)
    {
        if (report.ChangesAnalyzed == 0)
            return "none analyzed yet";

        string counts = $"{Number(report.ChangesAnalyzed)} analyzed, {Number(report.ChangesWithFindings)} with findings";
        return report.FirstChange is { } first && report.LastChange is { } last
            ? $"{counts} ({Date(first)} to {Date(last)})"
            : counts;
    }

    private static void WriteFindings(TextWriter writer, IReadOnlyList<RuleFindingCount> findings)
    {
        if (findings.Count == 0)
        {
            writer.Write("Findings on analyzed changes: none.\n");
            return;
        }

        writer.Write("Findings on analyzed changes:\n");
        (RuleFindingCount Finding, string Title)[] rows = [.. findings.Select(f => (f, Title(f.RuleId)))];
        int titleWidth = rows.Max(r => r.Title.Length);
        int countWidth = rows.Max(r => Number(r.Finding.Count).Length);
        foreach ((RuleFindingCount finding, string title) in rows)
        {
            string suppressed = finding.Suppressed > 0 ? $", {Number(finding.Suppressed)} suppressed" : string.Empty;
            writer.Write($"  {finding.RuleId}  {title.PadRight(titleWidth)}  {Number(finding.Count).PadLeft(countWidth)}{suppressed}\n");
        }
    }

    // A rule a newer CLI wrote has no title here (§4.5); never a title read from history.
    private static string Title(string ruleId) =>
        RuleCatalog.All.FirstOrDefault(r => string.Equals(r.Id, ruleId, StringComparison.Ordinal))?.Title ?? string.Empty;

    private static void Line(TextWriter writer, string label, string value) =>
        writer.Write(label.PadRight(LabelWidth) + value + "\n");

    private static string Count(long count, string noun) => $"{Number(count)} {noun}{(count == 1 ? string.Empty : "s")}";

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
