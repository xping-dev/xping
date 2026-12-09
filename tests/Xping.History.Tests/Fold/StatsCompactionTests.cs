// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.History.Fold;
using Xping.History.Model;
using Xping.History.Serialization;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Fold;

/// <summary>What compaction keeps for <c>xping stats</c> (Spec 083 §5.4, §6): <c>prunedRuns</c> and <c>changeTotals</c>.</summary>
public sealed class StatsCompactionTests
{
    private const string Key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";

    // ---- prunedRuns ----

    [Fact]
    public async Task RetentionAddsToPrunedRuns()
    {
        var history = new TestHistory();
        for (int day = 0; day < 10; day++)
            history.Add(Day(day), Pass(Key));
        await history.CompactAsync(After(Day(9)), retainDays: 3650);
        Assert.Equal(0, history.State!.PrunedRuns);

        // Three folded runs age out, and a backfilled one is folded and pruned at once: four.
        history.Add(Day(0.5), Pass(Key));
        CompactionPlan plan = await history.CompactAsync(After(Day(2)) + TimeSpan.FromDays(30), retainDays: 30);

        Assert.Equal(4, plan.DeletedRuns.Count);
        Assert.Equal(4, history.State!.PrunedRuns);

        await history.CompactAsync(After(Day(4)) + TimeSpan.FromDays(30), retainDays: 30);
        Assert.Equal(6, history.State!.PrunedRuns);
    }

    [Fact]
    public async Task DroppedRunsDoNotCountAsPruned()
    {
        var history = new TestHistory();
        string old = history.Add(Day(0), Pass(Key));
        byte[] content = history.Files[old];
        history.Add(Day(40), Pass(Key));
        await history.CompactAsync(After(Day(40)), retainDays: 30);
        Assert.Equal(1, history.State!.PrunedRuns);

        // Re-imported after pruning: dropped, since its job is already counted.
        history.Files[old] = content;
        CompactionPlan plan = await history.CompactAsync(After(Day(41)), retainDays: 30);

        Assert.Equal([old], plan.DroppedRuns);
        Assert.Equal(1, history.State!.PrunedRuns);
    }

    [Fact]
    public async Task ACompactionThatDeletesNothingKeepsPrunedRuns()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        history.Add(Day(40), Pass(Key));
        await history.CompactAsync(After(Day(40)), retainDays: 30);
        Assert.Equal(1, history.State!.PrunedRuns);

        history.Add(Day(41), Pass(Key));
        CompactionPlan plan = await history.CompactAsync(After(Day(41)), retainDays: 30);

        Assert.Empty(plan.DeletedRuns);
        Assert.Equal(1, history.State!.PrunedRuns);
    }

    // ---- changeTotals ----

    [Fact]
    public async Task OldChangeFilesFoldIntoChangeTotalsAndAreDeleted()
    {
        var history = new TestHistory();
        string first = history.AddChange(Day(1), Finding("XP001", 2, 1), Finding("XP003", 1));
        string suppressedOnly = history.AddChange(Day(2), Finding("XP001", 0, 1));
        string empty = history.AddChange(Day(3));
        string recent = history.AddChange(Day(40), Finding("XP009", 1));

        // Nothing to fold or prune but the change files: still a compaction.
        CompactionPlan plan = await history.CompactAsync(After(Day(40)), retainDays: 30);

        Assert.Equal(new[] { first, suppressedOnly, empty }.Order(StringComparer.Ordinal), plan.FoldedChanges);
        Assert.Empty(plan.FoldedRuns);
        Assert.Equal([recent], history.Changes);
        Assert.Equal(
            new[] { first, suppressedOnly, empty }.ToDictionary(p => p, _ => (ReadOnlyMemory<byte>?)null),
            plan.Changes().Where(c => c.Key.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal)).ToDictionary(c => c.Key, c => c.Value));

        ChangeTotals totals = history.State!.ChangeTotals!;
        Assert.Equal((3, 1, Day(1), Day(3)), (totals.Analyzed, totals.WithFindings, totals.FirstRecordedAt, totals.LastRecordedAt));
        Assert.Equal([Finding("XP001", 2, 2), Finding("XP003", 1)], totals.Findings);

        // A later fold adds to the totals.
        await history.CompactAsync(After(Day(80)), retainDays: 30);
        totals = history.State!.ChangeTotals!;
        Assert.Empty(history.Changes);
        Assert.Equal((4, 2, Day(1), Day(40)), (totals.Analyzed, totals.WithFindings, totals.FirstRecordedAt, totals.LastRecordedAt));
        Assert.Equal([Finding("XP001", 2, 2), Finding("XP003", 1), Finding("XP009", 1)], totals.Findings);
    }

    [Fact]
    public async Task ChangeFilesInsideRetentionStay()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        string change = history.AddChange(Day(10), Finding("XP001", 1));

        CompactionPlan plan = await history.CompactAsync(After(Day(10)), retainDays: 30);

        Assert.Empty(plan.FoldedChanges);
        Assert.Equal([change], history.Changes);
        Assert.Null(history.State!.ChangeTotals);

        CompactionPlan nothing = await history.CompactAsync(After(Day(11)), retainDays: 30);
        Assert.True(nothing.IsEmpty);
    }

    [Fact]
    public async Task AnInvalidChangeFileIsNeitherFoldedNorDeleted()
    {
        var history = new TestHistory();
        string valid = history.AddChange(Day(1), Finding("XP001", 1));
        ChangeFile misnamed = NewChange(99, Day(1), Finding("XP002", 1));
        string invalid = HistoryPaths.Change(Sha(100));
        history.Files[invalid] = HistoryJson.Write(misnamed);

        CompactionPlan plan = await history.CompactAsync(After(Day(100)), retainDays: 30);

        Diagnostic diagnostic = Assert.Single(plan.Diagnostics);
        Assert.Equal((DiagnosticCodes.HistoryFileInvalid, invalid), (diagnostic.Code, diagnostic.File));
        Assert.Equal([valid], plan.FoldedChanges);
        Assert.Equal([invalid], history.Changes);
        Assert.Equal(1, history.State!.ChangeTotals!.Analyzed);
    }

    [Fact]
    public async Task AChangeFileThatOverflowsTheTotalsIsNeitherFoldedNorDeleted()
    {
        var history = new TestHistory();
        string[] paths =
        [
            history.AddChange(Day(1), Finding("XP001", int.MaxValue)),
            history.AddChange(Day(2), Finding("XP001", int.MaxValue)),
        ];

        CompactionPlan plan = await history.CompactAsync(After(Day(100)), retainDays: 30);

        string folded = Assert.Single(plan.FoldedChanges);
        string kept = Assert.Single(paths, p => p != folded);
        Diagnostic diagnostic = Assert.Single(plan.Diagnostics);
        Assert.Equal((DiagnosticCodes.HistoryFileInvalid, kept), (diagnostic.Code, diagnostic.File));
        Assert.Equal([kept], history.Changes);
        Assert.Equal(new ChangeFindingCount("XP001", int.MaxValue, 0), Assert.Single(history.State!.ChangeTotals!.Findings));
    }

    [Fact]
    public async Task ANewerMajorChangeFileRefusesTheCompaction()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        history.Files[HistoryPaths.Change(Sha(1))] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"2.0\",\"kind\":\"change\"}\n");

        CompactionPlan plan = await HistoryCompaction.PlanAsync(
            history.Snapshot(),
            new HistoryOptions { Producer = HistoryModels.Producer, Window = 100, RetainDays = 30 },
            After(Day(0)),
            TestContext.Current.CancellationToken);

        Assert.Equal(CompactionRefusal.NewerMajor, plan.Refusal);
    }
}
