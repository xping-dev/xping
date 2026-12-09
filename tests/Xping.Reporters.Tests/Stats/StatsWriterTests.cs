// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using Json.Schema;
using Xping.Core.Results;
using Xping.Core.Stats;
using Xping.Reporters.Stats;
using Xping.Testing;

namespace Xping.Reporters.Tests.Stats;

/// <summary><c>xping stats</c>'s text and JSON (Spec 083 §4.5, §12.1).</summary>
public sealed class StatsWriterTests
{
    private static readonly ProducerInfo Producer = new(ProducerInfo.XpingName, "2.0.0");

    // Parsed once: the validator registers a schema by its $id and refuses to register it twice.
    private static readonly Lazy<JsonSchema> Schema = new(() =>
        JsonSchema.FromText(File.ReadAllText(RepositoryPaths.Combine("schema", "stats.schema.json"))));

    /// <summary>The report of §4.5's example.</summary>
    internal static StatsReport Example { get; } = new(
        FirstRun: new DateOnly(2026, 3, 4),
        LastRun: new DateOnly(2026, 12, 1),
        LastCompaction: new DateOnly(2026, 12, 1),
        Runs: 7830,
        TestResults: 1204312,
        FlakyResults: 412,
        FailedResults: 1033,
        Tests: 5012,
        Environments: 3,
        ChangesAnalyzed: 412,
        ChangesWithFindings: 9,
        FirstChange: new DateOnly(2026, 3, 10),
        LastChange: new DateOnly(2026, 12, 1),
        Findings: [new("XP001", 6, 1), new("XP003", 4, 0), new("XP009", 11, 0)],
        SkippedFiles: 0);

    /// <summary>A history with <c>meta.json</c> and nothing else.</summary>
    internal static StatsReport Empty { get; } = new(null, null, null, 0, 0, 0, 0, 0, 0, 0, 0, null, null, [], 0);

    [Fact]
    public void TheTextReportMatchesTheGolden()
    {
        Assert.Equal(Golden("report.txt"), Text(Example));
    }

    [Fact]
    public void TheJsonReportMatchesTheGolden()
    {
        Assert.Equal(Golden("report.json"), Json(Example));
    }

    [Fact]
    public void TheJsonValidatesAgainstTheSchema()
    {
        StatsReport skipped = Empty with { SkippedFiles = 2, ChangesAnalyzed = 1, FirstChange = new DateOnly(2026, 1, 1), LastChange = new DateOnly(2026, 1, 1) };
        foreach (StatsReport report in new[] { Example, Empty, skipped })
        {
            using JsonDocument document = JsonDocument.Parse(Json(report));
            EvaluationResults results = Schema.Value.Evaluate(
                document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });

            Assert.True(results.IsValid, Describe(results));
        }
    }

    [Fact]
    public void EmptyStatesAreWorded()
    {
        Assert.Equal(
            "History       no runs recorded yet\n"
            + "Runs          0 recorded\n"
            + "Test results  0\n"
            + "Tests         0 in 0 environments\n"
            + "Changes       none analyzed yet\n"
            + "\n"
            + "xping 2.0.0. Totals only: no repository, branch, test, file or user names. Nothing was sent anywhere.\n",
            Text(Empty));

        // Changes analyzed, none with a finding: the table says so.
        StatsReport noFindings = Empty with { ChangesAnalyzed = 3, FirstChange = new DateOnly(2026, 6, 1), LastChange = new DateOnly(2026, 6, 3) };
        string text = Text(noFindings);
        Assert.Contains("Changes       3 analyzed, 0 with findings (2026-06-01 to 2026-06-03)\n\nFindings on analyzed changes: none.\n", text, StringComparison.Ordinal);

        // Skipped files: one more line after Changes.
        Assert.Contains(
            "Changes       none analyzed yet\nSkipped       2 unreadable history files (warnings on stderr)\n",
            Text(Empty with { SkippedFiles = 2 }),
            StringComparison.Ordinal);

        // The JSON leaves every date out and writes every other property.
        Assert.Equal(
            """
            {
              "schemaVersion": "1.0",
              "producer": {
                "name": "xping",
                "version": "2.0.0"
              },
              "history": {},
              "runs": 0,
              "testResults": {
                "total": 0,
                "flaky": 0,
                "failed": 0
              },
              "tests": 0,
              "environments": 0,
              "changes": {
                "analyzed": 0,
                "withFindings": 0
              },
              "findings": [],
              "skippedFiles": 0
            }

            """.ReplaceLineEndings("\n"),
            Json(Empty));
    }

    [Fact]
    public void AnEmptyHistoryPrintsNoRate()
    {
        string text = Text(Empty with { Runs = 2, FirstRun = new DateOnly(2026, 1, 1), LastRun = new DateOnly(2026, 1, 2) });

        Assert.Contains("\nTest results  0\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("%", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownRuleIdHasNoTitle()
    {
        StatsReport report = Example with { Findings = [new("XP001", 6, 1), new("XP999", 2, 0)] };

        string[] lines = Text(report).Split('\n');

        Assert.Contains("  XP001  Assertion removed or weakened  6, 1 suppressed", lines);
        Assert.Contains("  XP999  " + new string(' ', "Assertion removed or weakened".Length) + "  2", lines);
    }

    [Fact]
    public void SuppressedIsLeftOutWhenZero()
    {
        StatsReport report = Example with { Findings = [new("XP003", 4, 0), new("XP004", 0, 3)] };

        string[] lines = Text(report).Split('\n');

        Assert.Contains("  XP003  Test skipped, disabled or deleted  4", lines);
        Assert.Contains("  XP004  " + "Class under test mocked".PadRight("Test skipped, disabled or deleted".Length) + "  0, 3 suppressed", lines);
    }

    [Theory]
    [InlineData(1, 0, 10000, "<0.1 %")]
    [InlineData(9999, 0, 10000, ">99.9 %")]
    [InlineData(40, 21, 1000, "6.1 %")]
    public void TheRateUsesSpec025Format(long flaky, long failed, long total, string rate)
    {
        string text = Text(Example with { TestResults = total, FlakyResults = flaky, FailedResults = failed });

        string expected = string.Create(
            CultureInfo.InvariantCulture, $"Test results  {total}: {flaky} flaky, {failed} failed ({rate} failed first time)\n");
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    // Run by hand after a layout change; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateGoldens()
    {
        File.WriteAllText(GoldenPath("report.txt"), Text(Example));
        File.WriteAllText(GoldenPath("report.json"), Json(Example));
    }

    internal static string Text(StatsReport report)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        StatsTextWriter.Write(report, Producer, writer);
        return writer.ToString();
    }

    internal static string Json(StatsReport report)
    {
        using var stream = new MemoryStream();
        StatsJsonWriter.Write(report, Producer, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string Golden(string name) => File.ReadAllText(GoldenPath(name)).ReplaceLineEndings("\n");

    private static string GoldenPath(string name) => RepositoryPaths.Combine("samples", "stats", name);

    private static string Describe(EvaluationResults results) =>
        string.Join(
            Environment.NewLine,
            (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));
}
