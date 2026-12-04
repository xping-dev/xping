// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Reporters.Layout;

namespace Xping.Reporters.Text;

/// <summary>How a text report shows the result's diagnostics (Spec 034 §6.5).</summary>
public enum DiagnosticsForm
{
    /// <summary>One count line: the diagnostics are on stderr beside the report.</summary>
    Count,

    /// <summary>A block listing each: a file has no stderr beside it.</summary>
    List,
}

/// <summary>
/// The text layout (Spec 034 §5–§7): header, findings by section and rule, suppressed findings,
/// summary. Reads the result and nothing else, so the same result always gives the same text.
/// </summary>
public static class TextReport
{
    /// <summary>
    /// Over this, the timing line names the slowest stage. Spec 038's <c>CheckBudget.Total</c> (Q24).
    /// </summary>
    /// <remarks>TODO(spec 038): use <c>CheckBudget.Total</c> once it exists.</remarks>
    private const long BudgetMs = 30_000;

    private const string Indent = "  ";

    /// <summary>Writes the report of <paramref name="result"/> to <paramref name="writer"/>, <c>\n</c> line ends.</summary>
    /// <param name="result">The result.</param>
    /// <param name="writer">Where to write. Nothing else is touched.</param>
    /// <param name="glyphs">The glyphs, and what recorded text may keep.</param>
    /// <param name="diagnostics">Counted (stdout) or listed (a file).</param>
    public static void Write(CheckResult result, TextWriter writer, ReportGlyphs glyphs, DiagnosticsForm diagnostics)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(glyphs);

        var report = new Writer(writer, glyphs);
        report.Block(Header(result, report));

        bool hints = result.Policy?.Authorship != Authorship.Agent;
        foreach (ReportSection section in ReportSections.Of(result))
            WriteSection(report, section, hints);

        WriteSuppressed(report, result);

        if (diagnostics == DiagnosticsForm.List && result.Diagnostics.Count > 0)
        {
            report.Block(
            [
                $"Diagnostics ({result.Diagnostics.Count.ToString(CultureInfo.InvariantCulture)})",
                string.Empty,
                .. result.Diagnostics.Select(diagnostic => Indent + report.Value(diagnostic.Code) + " " + report.Value(Format(diagnostic))),
            ]);
        }

        report.Block(Summary(result, diagnostics));
    }

    // ---- Header (§6.1) ----

    private static List<string> Header(CheckResult result, Writer report)
    {
        CheckInputs inputs = result.Inputs;
        List<string> lines = [What(result, report)];

        string inputLine = string.Join(' ', new[] { Changes(inputs), Results(result), History(inputs) }.Where(clause => clause is not null));
        if (inputLine.Length > 0)
            lines.Add(inputLine);

        if (Policy(result.Policy, report) is { } policy)
            lines.Add(policy);
        return lines;
    }

    private static string What(CheckResult result, Writer report)
    {
        CheckInputs inputs = result.Inputs;
        string? repository = inputs.Repository is { } repo ? report.Value(repo) : null;
        string subject;
        string? baseName = inputs.Base?.Ref;
        string? headName = inputs.Head?.Ref;
        string? age = null;

        switch (result.Mode)
        {
            case CheckMode.Local:
                subject = "Local check" + (repository is null ? string.Empty : " in " + repository);
                age = Age(inputs.Base?.FetchedAt, result.Timing?.StartedAt);
                break;
            case CheckMode.Batch:
                subject = "Batch analysis" + (repository is null ? string.Empty : " of " + repository);
                break;
            default:
                if (inputs.PullRequest is { } pr)
                {
                    subject = "Pull request #" + pr.Number.ToString(CultureInfo.InvariantCulture)
                        + (repository is null ? string.Empty : " in " + repository);
                    baseName = pr.BaseBranch ?? baseName;
                    headName = pr.HeadBranch ?? headName;
                }
                else
                {
                    subject = EventWord(inputs.Event) + (repository is null ? string.Empty : " to " + repository);
                }

                break;
        }

        if (inputs.Base is not { } @base)
            return subject + ".";

        string text = subject + ": base " + Side(baseName, @base.Sha, report) + (age is null ? string.Empty : $" ({age})");
        if (inputs.Head is { } head)
        {
            text += ", head " + Side(headName, head.Sha, report);
            if (result.Mode == CheckMode.Local && head.WorkingTree)
                text += " plus uncommitted changes";
        }

        return text + ".";
    }

    private static string EventWord(RunEvent? runEvent) => runEvent switch
    {
        RunEvent.Push => "Push",
        RunEvent.MergeQueue => "Merge queue run",
        RunEvent.Scheduled => "Scheduled run",
        RunEvent.Manual => "Manual run",
        RunEvent.WorkflowRun => "Workflow run",
        RunEvent.PullRequest => "Pull request run",
        _ => "Run",
    };

    private static string Side(string? name, string sha, Writer report)
    {
        string shortSha = report.Value(sha.Length > 7 ? sha[..7] : sha);
        return name is null ? shortSha : report.Value(name) + " " + shortSha;
    }

    // Spec 039 §7.2's wording.
    private static string? Age(DateTimeOffset? fetchedAt, DateTimeOffset? startedAt)
    {
        if (fetchedAt is not { } fetched || startedAt is not { } started)
            return null;

        TimeSpan age = started - fetched;
        if (age < TimeSpan.FromHours(1))
            return "fetched under an hour ago";
        if (age < TimeSpan.FromHours(48))
        {
            int hours = (int)age.TotalHours;
            return $"fetched {Plural(hours, "hour")} ago";
        }

        return $"fetched {Plural((int)age.TotalDays, "day")} ago";
    }

    private static string? Changes(CheckInputs inputs)
    {
        if (inputs.Changes is not { } changes)
            return null;

        string files = (changes.Files == 1 ? "1 file" : Number(changes.Files) + " files") + " changed";
        return changes.TestFiles switch
        {
            0 => files + ", no test files.",
            1 => files + ", 1 of them a test.",
            _ => files + ", " + Number(changes.TestFiles) + " of them tests.",
        };
    }

    private static string? Results(CheckResult result)
    {
        IReadOnlyList<ResultFileInput> results = result.Inputs.Results;
        if (results.Count == 0)
        {
            // An error result stopped before it read results: "none" would say it found none.
            return result.Outcome == CheckOutcome.Error ? null : "Results: none.";
        }

        int failed = results.Count(file => file.State == ResultFileState.Failed);
        ResultFileInput[] read = [.. results.Where(file => file.State != ResultFileState.Failed)];
        long executions = read.Sum(file => (long)(file.Executions ?? 0));
        string text = $"Results: {Plural(read.Length, "file")}, {Plural(executions, "execution")}";
        if (failed > 0)
            text += $"; {Plural(failed, "file")} unreadable";
        return text + ".";
    }

    private static string? History(CheckInputs inputs) => inputs.History switch
    {
        { State: HistoryState.Available, Runs: { } runs } => $"History: {Plural(runs, "run")}.",
        { State: HistoryState.Available } => "History: available.",
        { State: HistoryState.Missing } => "History: none; verdicts use the diff only.",
        { State: HistoryState.Unreadable } => "History: unreadable; verdicts use the diff only.",
        _ => null,
    };

    private static string? Policy(PolicySummary? policy, Writer report)
    {
        if (policy is null)
            return null;

        string? signals = policy.Signals.Count == 0
            ? null
            : string.Join("; ", policy.Signals.Select(signal => report.Value(WithoutFinalPeriod(signal.Text))));
        string WithSignals(string lead) => signals is null ? lead + "." : lead + ": " + signals + ".";

        // `applied` absent (a read file) reads as base; `applied: agent` reads as an agent policy whatever the authorship.
        if (policy.Applied == AppliedPolicy.Agent)
            return WithSignals("Agent policy");

        return policy.Authorship switch
        {
            Authorship.Agent => WithSignals("Agent PR, base policy (no agents overlay)"),
            Authorship.Human => signals is null ? null : WithSignals("Base policy"),
            _ => "Authorship unknown: base policy." + (signals is null ? string.Empty : " Signals: " + signals + "."),
        };
    }

    private static string WithoutFinalPeriod(string text) => text.EndsWith('.') ? text[..^1] : text;

    // ---- Findings (§6.2) ----

    private static void WriteSection(Writer report, ReportSection section, bool hints)
    {
        (string title, string glyph) = section.Kind switch
        {
            ReportSectionKind.Blocking => ("Blocking", report.Glyphs.Fail),
            ReportSectionKind.Warnings => ("Warnings", report.Glyphs.Warning),
            ReportSectionKind.FailingTests => ("Failing tests", report.Glyphs.Fail),
            ReportSectionKind.ExpectationsChanged => ("Expectations changed", report.Glyphs.Info),
            _ => ("Info", report.Glyphs.Info),
        };

        report.Block([$"{glyph} {title} ({Number(ReportSections.Count(section))})"]);

        // One rule each: the section title already says it.
        bool ruleHeaders = section.Kind is not (ReportSectionKind.FailingTests or ReportSectionKind.ExpectationsChanged);
        foreach (RuleGroup group in section.Groups)
        {
            List<string> lines = [];
            if (ruleHeaders)
                lines.Add(Indent + report.Value(group.RuleId) + " " + report.Value(group.Title));

            foreach (ReportedFinding finding in group.Findings)
            {
                lines.Add(Indent + Indent + FindingLine(report, glyph, null, finding));
                lines.Add(Indent + Indent + Indent + report.Value(finding.Message));
                lines.AddRange(finding.Evidence
                    .Where(item => item.Text.Length > 0)
                    .Select(item => Indent + Indent + Indent + report.Glyphs.Bullet + " " + report.Value(item.Text)));

                if (hints && finding.Level is PolicyLevel.Warn or PolicyLevel.Block && Hint(finding) is { } hint)
                    lines.Add(Indent + Indent + Indent + hint);
            }

            report.Block(lines);
        }
    }

    private static string FindingLine(Writer report, string glyph, string? ruleId, ReportedFinding finding)
    {
        List<string> head = [glyph];
        if (ruleId is not null)
            head.Add(report.Value(ruleId));

        string? subject = finding.Subject switch
        {
            ReportedTestSubject test => report.Value(CodeSpan.Of(test.Name)),
            ReportedFileSubject file => report.Value(CodeSpan.Of(file.Path)),
            _ => null,
        };
        if (subject is not null)
            head.Add(subject);

        string line = string.Join(' ', head);
        return finding.Locations.Count > 0 ? line + "  " + Location(report, finding.Locations[0]) : line;
    }

    private static string Location(Writer report, FindingLocation location)
    {
        string text = report.Value(location.Path);
        if (location.Span is { } span)
            text += ":" + Number(span.Line);
        if (location.Side == LocationSide.Base)
            text += location.HeadPath is { } headPath ? $" (base, now {report.Value(headPath)})" : " (base)";
        return text;
    }

    // Hint values keep what a command keeps (§6.2): SuppressionHints only returns values that
    // TerminalCharset.Command leaves unchanged, so they are printed as they are.
    private static string? Hint(ReportedFinding finding) => SuppressionHints.For(finding) switch
    {
        InlineHint inline => $"To suppress: add {CodeSpan.Of($"xping:ignore {inline.RuleId}: <why>")} to the test.",
        ConfigTestHint test => ConfigHint(test.RuleId, "test", test.Test, test.AppliesOnceMerged),
        ConfigPathHint path => ConfigHint(path.RuleId, "path", path.Path, appliesOnceMerged: true),
        _ => null,
    };

    private static string ConfigHint(string ruleId, string key, string value, bool appliesOnceMerged)
    {
        string entry = $"- {{ rules: [{ruleId}], {key}: {YamlString(value)}, reason: \"<why>\" }}";
        return $"To suppress: add to `suppressions` in .xping.yml: {CodeSpan.Of(entry)}"
            + (appliesOnceMerged ? " (applies once merged)." : ".");
    }

    // A YAML double-quoted string, so a name with ": " or " #" stays one value.
    private static string YamlString(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    // ---- Suppressed (§6.3) ----

    private static void WriteSuppressed(Writer report, CheckResult result)
    {
        if (result.Suppressed.Count == 0)
            return;

        int added = result.Suppressed.Count(finding => finding.Suppression?.AddedInChange == true);
        string count = Number(result.Suppressed.Count) + (added > 0 ? $", {Number(added)} added in this change" : string.Empty);
        report.Block([$"{report.Glyphs.Suppressed} Suppressed ({count})"]);

        List<string> lines = [];
        foreach (ReportedFinding finding in result.Suppressed)
        {
            lines.Add(Indent + Indent + FindingLine(report, report.Glyphs.Suppressed, finding.RuleId, finding));
            lines.Add(Indent + Indent + Indent + report.Value(finding.Message));
            if (finding.Suppression is { } suppression)
                lines.Add(Indent + Indent + Indent + SuppressionLine(report, suppression));
        }

        report.Block(lines);
    }

    private static string SuppressionLine(Writer report, ReportedSuppression suppression)
    {
        string at = report.Value(suppression.File) + ":" + Number(suppression.Line);
        string where = suppression.Source switch
        {
            SuppressionSource.Inline => "inline at " + at,
            SuppressionSource.Config => "in " + at,
            _ => "at " + at,
        };

        bool added = suppression.AddedInChange == true;
        return (added ? report.Glyphs.Warning + " " : string.Empty)
            + "Suppressed " + where
            + (added ? ", added in this change" : string.Empty)
            + ": \"" + report.Value(suppression.Reason) + "\"";
    }

    // ---- Summary (§6.4, §6.5) ----

    private static List<string> Summary(CheckResult result, DiagnosticsForm diagnostics)
    {
        ReportCounts counts = ReportCounts.Of(result);
        string exit = $" Exit {result.ExitCode.ToString(CultureInfo.InvariantCulture)}.";
        string countList = CountList(counts);

        string summary = result.Outcome switch
        {
            CheckOutcome.Block => $"Blocked: {countList}.",
            CheckOutcome.Warn => $"Passed with warnings: {countList}.",
            CheckOutcome.Pass when result.Findings.Count == 0 && result.Suppressed.Count == 0 => "Passed: no findings.",
            CheckOutcome.Pass => $"Passed: {countList}.",
            _ => result.ExitCode switch
            {
                ExitCodes.InputError => "Check failed: invalid input.",
                ExitCodes.InternalError => "Check failed: internal error.",
                _ => "Check failed.",
            },
        };

        List<string> lines = [summary + exit];

        if (diagnostics == DiagnosticsForm.Count && result.Diagnostics.Count > 0)
        {
            string[] parts =
            [
                .. new[]
                {
                    counts.DiagnosticErrors > 0 ? Plural(counts.DiagnosticErrors, "error") : null,
                    counts.DiagnosticWarnings > 0 ? Plural(counts.DiagnosticWarnings, "warning") : null,
                    counts.DiagnosticInfos > 0 ? Number(counts.DiagnosticInfos) + " info" : null,
                }.OfType<string>(),
            ];
            lines.Add($"Diagnostics: {string.Join(", ", parts)} (on stderr).");
        }

        if (result.Timing is { } timing)
            lines.Add(Timing(timing));
        return lines;
    }

    private static string CountList(ReportCounts counts)
    {
        string?[] parts =
        [
            counts.Blocking > 0 ? Number(counts.Blocking) + " blocking" : null,
            counts.Warnings > 0 ? Plural(counts.Warnings, "warning") : null,
            counts.FailingTests > 0 ? Plural(counts.FailingTests, "failing test") : null,
            counts.ExpectationsChanged > 0 ? Plural(counts.ExpectationsChanged, "expectation") + " changed" : null,
            counts.Info > 0 ? Number(counts.Info) + " info" : null,
            counts.Suppressed > 0
                ? Number(counts.Suppressed) + " suppressed"
                    + (counts.SuppressedNew > 0 ? $" ({Number(counts.SuppressedNew)} added in this change)" : string.Empty)
                : null,
        ];
        return string.Join(", ", parts.OfType<string>());
    }

    private static string Timing(CheckTiming timing)
    {
        string took = "Took " + Seconds(timing.DurationMs);
        if (timing.DurationMs <= BudgetMs)
            return took + ".";

        took += $", over the {(BudgetMs / 1000).ToString(CultureInfo.InvariantCulture)} s budget";
        StageTiming? slowest = null;
        foreach (StageTiming stage in timing.Stages)
        {
            if (slowest is null || stage.DurationMs > slowest.DurationMs)
                slowest = stage;
        }

        return slowest is null ? took + "." : $"{took} ({TerminalText.Printable(slowest.Name, TerminalCharset.Ascii)} {Seconds(slowest.DurationMs)}).";
    }

    private static string Seconds(long milliseconds) =>
        Math.Round(milliseconds / 1000m, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) + " s";

    /// <summary>Spec 005 §8's <c>file:line:column: message</c>, leaving out the parts a diagnostic doesn't have.</summary>
    private static string Format(Diagnostic diagnostic)
    {
        if (diagnostic.File is null)
            return diagnostic.Message;

        string location = diagnostic.File;
        if (diagnostic.Line is { } line)
        {
            location += ":" + Number(line);
            if (diagnostic.Column is { } column)
                location += ":" + Number(column);
        }

        return $"{location}: {diagnostic.Message}";
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Plural(long count, string noun) => $"{Number(count)} {noun}{(count == 1 ? string.Empty : "s")}";

    /// <summary>Writes blocks separated by one empty line, every line ended by <c>\n</c>.</summary>
    private sealed class Writer(TextWriter writer, ReportGlyphs glyphs)
    {
        private bool _started;

        public ReportGlyphs Glyphs { get; } = glyphs;

        /// <summary>A value from the result, made printable.</summary>
        public string Value(string value) => TerminalText.Printable(value, Glyphs.Charset);

        public void Block(List<string> lines)
        {
            if (lines.Count == 0)
                return;
            if (_started)
                writer.Write('\n');
            _started = true;
            foreach (string line in lines)
            {
                writer.Write(line);
                writer.Write('\n');
            }
        }
    }
}
