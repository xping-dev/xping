// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Stats;

/// <summary>
/// The totals <c>xping stats</c> prints (Spec 083 §4.4, §9): numbers, dates and rule IDs only, never
/// a name. Every total covers the whole history. Here so the writers, which may not reference
/// history, can read it.
/// </summary>
/// <param name="FirstRun">The earliest <c>firstSeen</c> of any entry; null without runs.</param>
/// <param name="LastRun">The latest window sample of any entry; null without runs.</param>
/// <param name="LastCompaction"><c>state.compactedAt</c>; null when never compacted.</param>
/// <param name="Runs">Run files over the history's life: pruned, folded and pending.</param>
/// <param name="TestResults">One per test, target and environment per run.</param>
/// <param name="FlakyResults">Results that passed after a failed attempt.</param>
/// <param name="FailedResults">Results that failed.</param>
/// <param name="Tests">Distinct test keys, after aliases.</param>
/// <param name="Environments">Distinct environment keys.</param>
/// <param name="ChangesAnalyzed">Change files folded and on the branch.</param>
/// <param name="ChangesWithFindings">Of those, the ones with a finding that isn't suppressed.</param>
/// <param name="FirstChange">The earliest change's <c>recordedAt</c>; null without changes.</param>
/// <param name="LastChange">The latest change's <c>recordedAt</c>; null without changes.</param>
/// <param name="Findings">Per rule, sorted by rule ID, ordinal; rules with neither count are left out.</param>
/// <param name="SkippedFiles">History files left out for bad content.</param>
public sealed record StatsReport(
    DateOnly? FirstRun,
    DateOnly? LastRun,
    DateOnly? LastCompaction,
    long Runs,
    long TestResults,
    long FlakyResults,
    long FailedResults,
    int Tests,
    int Environments,
    int ChangesAnalyzed,
    int ChangesWithFindings,
    DateOnly? FirstChange,
    DateOnly? LastChange,
    IReadOnlyList<RuleFindingCount> Findings,
    int SkippedFiles)
{
    /// <summary>The <c>schemaVersion</c> of <c>schema/stats.schema.json</c> the JSON writer emits.</summary>
    public const string CurrentSchemaVersion = "1.0";
}

/// <summary>One rule's findings on analyzed changes.</summary>
/// <param name="RuleId">The rule, <c>XP</c> and three digits.</param>
/// <param name="Count">Resolved findings, any level.</param>
/// <param name="Suppressed">Suppressed findings.</param>
public sealed record RuleFindingCount(string RuleId, long Count, long Suppressed);
