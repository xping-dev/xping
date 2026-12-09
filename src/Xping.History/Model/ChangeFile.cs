// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Model;

/// <summary>
/// <c>changes/&lt;xx&gt;/&lt;commitSha&gt;.json</c> (Spec 083 §5.3): the findings counts of one
/// default-branch commit's first-parent change, written once by <c>record</c>. Rule IDs and counts
/// only: no messages, paths, test names, levels or people.
/// </summary>
/// <param name="Producer">The Xping CLI that wrote the file.</param>
/// <param name="CommitSha">H, the commit <c>record</c> ran on; it names the file.</param>
/// <param name="ParentSha">P, H's first parent.</param>
/// <param name="RecordedAt">When <c>record</c> wrote the file.</param>
/// <param name="Findings">One item per rule with a finding or a suppressed finding; empty when nothing was found.</param>
public sealed record ChangeFile(
    HistoryProducer Producer,
    string CommitSha,
    string ParentSha,
    DateTimeOffset RecordedAt,
    IReadOnlyList<ChangeFindingCount> Findings);

/// <summary>One rule's counts in a change file or in <see cref="ChangeTotals"/>.</summary>
/// <param name="RuleId">The rule, <c>XP</c> and three digits.</param>
/// <param name="Count">Resolved findings, any level.</param>
/// <param name="Suppressed">Suppressed findings.</param>
public sealed record ChangeFindingCount(string RuleId, int Count, int Suppressed);

/// <summary><c>state.changeTotals</c> (Spec 083 §6): the change files compaction has folded and deleted.</summary>
/// <param name="Analyzed">Change files folded, from 1.</param>
/// <param name="WithFindings">Folded files with an item whose <c>count</c> is above 0.</param>
/// <param name="FirstRecordedAt">The earliest folded <c>recordedAt</c>.</param>
/// <param name="LastRecordedAt">The latest folded <c>recordedAt</c>.</param>
/// <param name="Findings">Summed per rule, possibly empty.</param>
public sealed record ChangeTotals(
    int Analyzed,
    int WithFindings,
    DateTimeOffset FirstRecordedAt,
    DateTimeOffset LastRecordedAt,
    IReadOnlyList<ChangeFindingCount> Findings);
