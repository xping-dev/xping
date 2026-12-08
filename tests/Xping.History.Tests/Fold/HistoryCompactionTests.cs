// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.History.Fold;
using Xping.History.Model;
using Xping.History.Serialization;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Fold;

public sealed class HistoryCompactionTests
{
    private const string Key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";

    [Fact]
    public async Task AShrunkWindowIsCut()
    {
        (string a, string b) = KeysInTwoShards();
        var history = new TestHistory();
        for (int day = 0; day < 5; day++)
            history.Add(Day(day), Pass(a), Pass(b));
        await history.CompactAsync(After(Day(4)), window: 5);

        history.Add(Day(5), Pass(a));
        CompactionPlan plan = await history.CompactAsync(After(Day(5)), window: 3);

        // b's shard is rewritten though no run touched it.
        Assert.Equal(new[] { HistoryPaths.Shard(a), HistoryPaths.Shard(b) }.Order(StringComparer.Ordinal), plan.Shards.Keys);
        Assert.Equal(3, history.State!.Window);
        Assert.Equal([Day(3), Day(4), Day(5)], history.Entry(a)!.Window.Select(s => s.StartedAt));
        Assert.Equal([Day(2), Day(3), Day(4)], history.Entry(b)!.Window.Select(s => s.StartedAt));
        Assert.Equal(5, history.Entry(b)!.Runs);
    }

    [Fact]
    public async Task AGrownWindowFillsFromNewRuns()
    {
        var history = new TestHistory();
        for (int day = 0; day < 5; day++)
            history.Add(Day(day), Pass(Key));
        await history.CompactAsync(After(Day(4)), window: 3);

        history.Add(Day(5), Pass(Key));
        await history.CompactAsync(After(Day(5)), window: 5);

        Assert.Equal([Day(2), Day(3), Day(4), Day(5)], history.Entry(Key)!.Window.Select(s => s.StartedAt));
        Assert.Equal(5, history.State!.Window);
    }

    [Theory]
    [InlineData("invalid state")]
    [InlineData("invalid shard")]
    [InlineData("shards without state")]
    [InlineData("newer major")]
    public async Task CompactionRefusesADamagedState(string damage)
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        await history.CompactAsync(After(Day(0)));
        history.Add(Day(1), Pass(Key));

        string shard = HistoryPaths.Shard(Key);
        switch (damage)
        {
            case "invalid state":
                history.Files[HistoryPaths.State] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"1.0\",\"kind\":\"state\"}\n");
                break;
            case "invalid shard":
                history.Files[shard] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"1.0\",\"kind\":\"shard\",\"entries\":[{}]}\n");
                break;
            case "shards without state":
                history.Files.Remove(HistoryPaths.State);
                break;
            default:
                history.Files[shard] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"2.0\",\"kind\":\"shard\"}\n");
                break;
        }

        CompactionPlan plan = await HistoryCompaction.PlanAsync(
            history.Snapshot(),
            new HistoryOptions { Producer = HistoryModels.Producer, Window = 100, RetainDays = 90 },
            After(Day(1)),
            TestContext.Current.CancellationToken);

        Assert.True(plan.Refused);
        Assert.True(plan.IsEmpty);
        Assert.Empty(plan.Changes());
        Assert.Equal(damage == "newer major" ? CompactionRefusal.NewerMajor : CompactionRefusal.DamagedHistory, plan.Refusal);
        Assert.NotEmpty(plan.Diagnostics);
    }

    [Fact]
    public async Task RetentionKeepsTheCounters()
    {
        var history = new TestHistory();
        for (int day = 0; day < 450; day++)
            history.Add(Day(day), Pass(Key));

        DateTimeOffset now = After(Day(449));
        CompactionPlan plan = await history.CompactAsync(now, retainDays: 30);

        StatsEntry entry = history.Entry(Key)!;
        Assert.Equal(450, entry.Runs);
        Assert.Equal(450, entry.RunsSinceLastFailure);
        Assert.Equal(0, entry.FinalFailures + entry.FlakyRuns);

        DateTimeOffset cutoff = now.AddDays(-30);
        Assert.All(history.State!.Folded, f => Assert.True(f.StartedAt >= cutoff));
        Assert.Equal(history.Runs, history.State.Folded.Select(f => f.Path));
        Assert.Equal(450 - history.Runs.Count, plan.DeletedRuns.Count);
        Assert.Equal(cutoff, history.State.PrunedBefore);
    }

    [Fact]
    public async Task ARunReaddedAfterPruningIsNotFoldedTwice()
    {
        var history = new TestHistory();
        string old = history.Add(Day(0), Fail(Key));
        byte[] content = history.Files[old];
        history.Add(Day(40), Pass(Key));
        await history.CompactAsync(After(Day(40)), retainDays: 30);
        Assert.DoesNotContain(old, history.Runs);

        // A re-import (record again, or backfill) of the pruned job.
        history.Files[old] = content;
        Assert.Equal(2, (await history.ViewAsync()).Find(Key, Env, null)!.Runs);
        CompactionPlan plan = await history.CompactAsync(After(Day(41)), retainDays: 30);

        Assert.Equal([old], plan.DroppedRuns);
        Assert.Equal([old], plan.DeletedRuns);
        Assert.Empty(plan.FoldedRuns);
        Assert.DoesNotContain(old, history.Runs);
        Assert.Equal(2, history.Entry(Key)!.Runs);
        Assert.Equal(1, history.Entry(Key)!.FinalFailures);
    }

    [Fact]
    public async Task PrunedBeforeMovesOnlyWhenAFileIsDeleted()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        await history.CompactAsync(After(Day(0)), retainDays: 30);
        Assert.Null(history.State!.PrunedBefore);

        history.Add(Day(1), Pass(Key));
        DateTimeOffset now = After(Day(31));
        await history.CompactAsync(now, retainDays: 30);
        Assert.Equal(now.AddDays(-30), history.State!.PrunedBefore);

        history.Add(Day(32), Pass(Key));
        await history.CompactAsync(After(Day(32)), retainDays: 30);
        Assert.Equal(now.AddDays(-30), history.State!.PrunedBefore);
    }

    [Fact]
    public async Task PendingRunsAreNeverPruned()
    {
        var history = new TestHistory();
        history.Add(Day(100), Pass(Key));
        await history.CompactAsync(After(Day(100)), retainDays: 30);

        // A backfill older than the retention cutoff, before anything was pruned: folded first, then
        // deleted. A run inside the settle time stays.
        string backfilled = history.Add(Day(10), Fail(Key));
        string recent = history.Add(Day(120), Pass(Key));
        CompactionPlan plan = await history.CompactAsync(Day(120).AddHours(1), retainDays: 30);

        Assert.Equal([backfilled], plan.FoldedRuns);
        Assert.Equal([backfilled], plan.DeletedRuns);
        Assert.Empty(plan.DroppedRuns);
        Assert.Contains(recent, history.Runs);
        Assert.Equal(2, history.Entry(Key)!.Runs);
        Assert.Equal(1, history.Entry(Key)!.FinalFailures);
    }

    [Fact]
    public async Task FoldMarkersFollowTheFoldedList()
    {
        var history = new TestHistory();
        string first = history.Add(Day(0), Pass(Key));
        string second = history.Add(Day(40), Pass(Key));
        await history.CompactAsync(After(Day(40)), retainDays: 3650);
        Assert.Equal([HistoryPaths.FoldMarker(first), HistoryPaths.FoldMarker(second)], Markers());
        Assert.All(Markers(), m => Assert.Empty(history.Files[m]));

        // Retention deletes the first run and its marker; a backfill folded and pruned at once gets none.
        history.Add(Day(1), Fail(Key));
        string third = history.Add(Day(50), Pass(Key));
        await history.CompactAsync(After(Day(50)), retainDays: 30);

        Assert.Equal(history.State!.Folded.Select(f => HistoryPaths.FoldMarker(f.Path)), Markers());
        Assert.Equal([HistoryPaths.FoldMarker(second), HistoryPaths.FoldMarker(third)], Markers());

        IReadOnlyList<string> Markers() => [.. history.Files.Keys.Where(k => k.StartsWith(HistoryPaths.Folded, StringComparison.Ordinal))];
    }

    // The other settle tests are relative to SettleTime; this pins the value Specs 006 §7.6, 041, 052
    // and 066 state, so check's pending-run read can't quietly grow again.
    [Fact]
    public void TheSettleTimeIsSixHours() => Assert.Equal(TimeSpan.FromHours(6), HistoryCompaction.SettleTime);

    [Fact]
    public async Task RunsInsideTheSettleTimeStayPending()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        string recent = history.Add(Day(2), Pass(Key));

        CompactionPlan plan = await history.CompactAsync(Day(2) + HistoryCompaction.SettleTime - TimeSpan.FromMinutes(1));

        Assert.Single(plan.FoldedRuns);
        Assert.DoesNotContain(recent, history.State!.Folded.Select(f => f.Path));
        Assert.Contains(recent, history.Runs);
        Assert.Equal(1, history.Entry(Key)!.Runs);

        CompactionPlan again = await history.CompactAsync(Day(2) + HistoryCompaction.SettleTime);
        Assert.Equal([recent], again.FoldedRuns);
    }

    [Fact]
    public async Task ASecondCompactionIsEmpty()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        await history.CompactAsync(After(Day(0)));

        CompactionPlan second = await history.CompactAsync(After(Day(0)));

        Assert.True(second.IsEmpty);
        Assert.False(second.Refused);
        Assert.Empty(second.Changes());
    }

    [Fact]
    public async Task InvalidRunFilesAreNeitherFoldedNorDeleted()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        string invalid = HistoryPaths.Runs + "broken.json";
        history.Files[invalid] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"1.0\",\"kind\":\"run\"}\n");

        CompactionPlan plan = await history.CompactAsync(After(Day(400)), retainDays: 30);

        Diagnostic diagnostic = Assert.Single(plan.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, diagnostic.Code);
        Assert.Equal(invalid, diagnostic.File);
        Assert.Contains(invalid, history.Runs);
        Assert.DoesNotContain(invalid, plan.DeletedRuns);
        Assert.DoesNotContain(invalid, history.State!.Folded.Select(f => f.Path));
    }

    [Fact]
    public async Task TheCommittedFilesAreCanonical()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key), Flaky("fp:x"));
        CompactionPlan plan = await history.CompactAsync(After(Day(0)));

        foreach ((string path, ReadOnlyMemory<byte>? content) in plan.Changes())
        {
            if (path == HistoryPaths.State)
                Assert.True(HistoryJson.ReadState(content!.Value, path).IsValid);
            else if (path.StartsWith(HistoryPaths.Folded, StringComparison.Ordinal))
                Assert.True(content!.Value.IsEmpty);
            else
                Assert.True(HistoryJson.ReadShard(content!.Value, path, 100).IsValid);
        }

        Assert.Equal(HistoryModels.Producer, history.State!.Producer);
        Assert.Equal(After(Day(0)), history.State.CompactedAt);
    }

    internal static (string A, string B) KeysInTwoShards()
    {
        const string a = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
        for (int i = 0; ; i++)
        {
            string b = $"fqn:Acme.Shop.Tests.Other{i}.Runs";
            if (HistoryPaths.Shard(b) != HistoryPaths.Shard(a))
                return (a, b);
        }
    }
}
