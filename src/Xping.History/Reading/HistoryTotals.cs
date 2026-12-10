// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Stats;
using Xping.History.Fold.Internals;
using Xping.History.Model;

namespace Xping.History.Reading;

/// <summary>The totals of <c>xping stats</c> (Spec 083 §4.4). Pure: no IO, no clock.</summary>
public static class HistoryTotals
{
    /// <summary>Counts a whole history.</summary>
    /// <param name="view">
    /// The history, loaded with every shard (<see cref="HistoryReadOptions.DeclarationKeys"/> null):
    /// a view of some keys gives totals of those keys only.
    /// </param>
    /// <param name="changes">The valid change files on the branch.</param>
    /// <param name="skippedChangeFiles">Change files left out for bad content.</param>
    /// <returns>The totals.</returns>
    /// <exception cref="OverflowException">A total doesn't fit the report.</exception>
    public static StatsReport Compute(HistoryView view, IReadOnlyList<ChangeFile> changes, int skippedChangeFiles)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentOutOfRangeException.ThrowIfNegative(skippedChangeFiles);

        IReadOnlyList<StatsEntry> entries = view.Entries;
        StatsState? state = view.State;

        var tally = new ChangeTally();
        if (state?.ChangeTotals is { } totals)
            tally.Add(totals);
        foreach (ChangeFile change in changes)
            tally.Add(change);

        return new StatsReport(
            FirstRun: entries.Count == 0 ? null : Day(entries.Min(e => e.FirstSeen)),
            LastRun: entries.Count == 0 ? null : Day(entries.Max(e => e.Window.Max(s => s.StartedAt))),
            LastCompaction: state is null ? null : Day(state.CompactedAt),
            Runs: checked((state?.PrunedRuns ?? 0) + (state?.Folded.Count ?? 0) + view.PendingRuns.Count),
            TestResults: entries.Sum(e => (long)e.Runs),
            FlakyResults: entries.Sum(e => (long)e.FlakyRuns),
            FailedResults: entries.Sum(e => (long)e.FinalFailures),
            Tests: entries.Select(e => e.Key).Distinct(StringComparer.Ordinal).Count(),
            Environments: entries.Select(e => e.EnvironmentKey).Distinct(StringComparer.Ordinal).Count(),
            ChangesAnalyzed: checked((int)tally.Analyzed),
            ChangesWithFindings: checked((int)tally.WithFindings),
            FirstChange: tally.First is { } first ? Day(first) : null,
            LastChange: tally.Last is { } last ? Day(last) : null,
            Findings: [.. tally.Findings.Select(f => new RuleFindingCount(f.RuleId, f.Count, f.Suppressed))],
            SkippedFiles: checked(view.SkippedFiles + skippedChangeFiles));
    }

    // Spec 083 §2: UTC calendar dates.
    private static DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);
}
