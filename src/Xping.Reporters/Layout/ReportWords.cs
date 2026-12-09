// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Results;
using Xping.Core.Runs;

namespace Xping.Reporters.Layout;

/// <summary>
/// Wording every medium shares (Spec 034 §6), so the log and the comment say the same thing. Nothing
/// here holds a string from the result: each medium makes those safe its own way.
/// </summary>
internal static class ReportWords
{
    public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Plural(long count, string noun) => $"{Number(count)} {noun}{(count == 1 ? string.Empty : "s")}";

    /// <summary>Spec 034 §6.4's count list, zero counts left out.</summary>
    public static string CountList(ReportCounts counts)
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
                    + (counts.SuppressedInChange > 0 ? $" ({Number(counts.SuppressedInChange)} added in this change)" : string.Empty)
                : null,
        ];
        return string.Join(", ", parts.OfType<string>());
    }

    /// <summary>Spec 034 §6.1's event word, for a CI run without a pull request.</summary>
    public static string EventWord(RunEvent? runEvent) => runEvent switch
    {
        RunEvent.Push => "Push",
        RunEvent.MergeQueue => "Merge queue run",
        RunEvent.Scheduled => "Scheduled run",
        RunEvent.Manual => "Manual run",
        RunEvent.WorkflowRun => "Workflow run",
        RunEvent.PullRequest => "Pull request run",
        _ => "Run",
    };

    /// <summary>Spec 034 §6.1's changes clause.</summary>
    public static string? Changes(CheckInputs inputs)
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

    /// <summary>Spec 034 §6.1's results clause.</summary>
    public static string? Results(CheckResult result)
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

    /// <summary>Spec 034 §6.1's history clause.</summary>
    public static string? History(CheckInputs inputs) => inputs.History switch
    {
        { State: HistoryState.Available, Runs: { } runs } => $"History: {Plural(runs, "run")}.",
        { State: HistoryState.Available } => "History: available.",
        { State: HistoryState.Missing } => "History: none; verdicts use the diff only.",
        { State: HistoryState.Unreadable } => "History: unreadable; verdicts use the diff only.",
        _ => null,
    };

    /// <summary>Spec 034 §6.1's line 2: the changes, results and history clauses that apply.</summary>
    public static string Inputs(CheckResult result) =>
        string.Join(' ', new[] { Changes(result.Inputs), Results(result), History(result.Inputs) }.OfType<string>());

    /// <summary>
    /// Spec 034 §6.1's line 3, or null when it has nothing to say.
    /// </summary>
    /// <param name="policy">The policy.</param>
    /// <param name="signals">The signals as the medium shows them, joined; null when there are none.</param>
    public static string? Policy(PolicySummary? policy, string? signals)
    {
        if (policy is null)
            return null;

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

    /// <summary>A signal's text as the policy line joins it: without its final period.</summary>
    public static string WithoutFinalPeriod(string text) => text.EndsWith('.') ? text[..^1] : text;

    /// <summary>
    /// Spec 034 §6.2's hint sentence. Values are printed as they are: <see cref="SuppressionHints"/>
    /// returns only values a command keeps.
    /// </summary>
    public static string? Hint(SuppressionHint? hint) => hint switch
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
}
