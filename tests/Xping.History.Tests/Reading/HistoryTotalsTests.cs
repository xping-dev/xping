// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Stats;
using Xping.History.Model;
using Xping.History.Reading;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.History.Tests.Fold;
using Xping.Testing;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Reading;

/// <summary><c>xping stats</c>'s totals (Spec 083 §4.4).</summary>
public sealed class HistoryTotalsTests
{
    private const string A = HistoryModels.AddsItem;
    private const string B = HistoryModels.RemovesItem;
    private const string Fp = HistoryModels.Fingerprinted;
    private const string Linux = "linux-x64/test";
    private const string Windows = "windows-x64/test";

    private static readonly string Fixture = RepositoryPaths.Combine("samples", "stats", "history");

    // One instance, so reports compare as records with the findings compared apart.
    private static readonly RuleFindingCount[] NoFindings = [];

    [Fact]
    public async Task HistoryTotalsMatchTheFixture()
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(Fixture, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(Fixture, file).Replace('\\', '/')] = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);

        StatsReport report = await TotalsAsync(new MemorySnapshot(files));

        // Counted by hand from the runs and change files RegenerateStatsHistory writes.
        Assert.Equal(
            new StatsReport(
                FirstRun: new DateOnly(2026, 6, 1),
                LastRun: new DateOnly(2026, 7, 12),
                LastCompaction: new DateOnly(2026, 7, 11),
                Runs: 6,
                TestResults: 10,
                FlakyResults: 1,
                FailedResults: 2,
                Tests: 2,
                Environments: 2,
                ChangesAnalyzed: 5,
                ChangesWithFindings: 2,
                FirstChange: new DateOnly(2026, 6, 2),
                LastChange: new DateOnly(2026, 7, 12),
                Findings: NoFindings,
                SkippedFiles: 0),
            report with { Findings = NoFindings });
        Assert.Equal([new("XP001", 2, 3), new("XP003", 1, 1), new RuleFindingCount("XP009", 1, 0)], report.Findings);
    }

    [Fact]
    public async Task AnEmptyHistoryHasZerosAndNoDates()
    {
        StatsReport report = await TotalsAsync(new TestHistory().Snapshot());

        Assert.Equal(new StatsReport(null, null, null, 0, 0, 0, 0, 0, 0, 0, 0, null, null, NoFindings, 0), report with { Findings = NoFindings });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public async Task PrunedRunsCountInRuns()
    {
        var history = new TestHistory();
        for (int day = 0; day < 5; day++)
            history.Add(Day(day), Pass(A));
        await history.CompactAsync(After(Day(3)) + TimeSpan.FromDays(30), retainDays: 30);
        Assert.Equal(4, history.State!.PrunedRuns);
        Assert.Single(history.Runs);

        StatsReport report = await TotalsAsync(history.Snapshot());

        Assert.Equal(5, report.Runs);
        Assert.Equal(5, report.TestResults);
    }

    [Fact]
    public async Task AFingerprintAliasCountsAsOneTest()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.Add(Day(1), Linux, [Alias(A, Fp)], Pass(Fp));
        history.Add(Day(1), Windows, [Alias(A, Fp)], Pass(Fp));
        await history.CompactAsync(After(Day(0)));

        StatsReport report = await TotalsAsync(history.Snapshot());

        Assert.Equal((1, 2, 3L), (report.Tests, report.Environments, report.TestResults));
    }

    [Fact]
    public async Task PendingRunsCount()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A), Fail(B));
        await history.CompactAsync(After(Day(0)));
        history.Add(Day(1), Flaky(A));
        history.Add(Day(2), Pass(B));

        HistoryView view = await history.ViewAsync();
        StatsReport report = HistoryTotals.Compute(view, [], 0);

        Assert.Equal(2, view.PendingRuns.Count);
        Assert.Equal(3, report.Runs);
        Assert.Equal((4L, 1L, 1L), (report.TestResults, report.FlakyResults, report.FailedResults));
        Assert.Equal((new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 3)), (report.FirstRun, report.LastRun));
    }

    [Fact]
    public async Task TotalsAddChangeTotalsAndChangeFiles()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.AddChange(Day(0), Finding("XP001", 1));
        history.AddChange(Day(1), Finding("XP003", 0, 1));
        await history.CompactAsync(After(Day(40)), retainDays: 30);
        Assert.Equal(2, history.State!.ChangeTotals!.Analyzed);
        Assert.Empty(history.Changes);

        ChangeFile[] changes =
        [
            NewChange(1, Day(41), Finding("XP001", 2, 1)),
            NewChange(2, Day(42), Finding("XP004", 0, 1)),
        ];
        StatsReport report = HistoryTotals.Compute(await history.ViewAsync(), changes, skippedChangeFiles: 2);

        Assert.Equal((4, 2), (report.ChangesAnalyzed, report.ChangesWithFindings));
        Assert.Equal((new DateOnly(2026, 6, 1), new DateOnly(2026, 7, 13)), (report.FirstChange, report.LastChange));
        Assert.Equal([new("XP001", 3, 1), new("XP003", 0, 1), new RuleFindingCount("XP004", 0, 1)], report.Findings);
        Assert.Equal(2, report.SkippedFiles);
    }

    [Fact]
    public async Task SkippedFilesCountInvalidRunsAndShards()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        await history.CompactAsync(After(Day(0)));
        history.Files[HistoryPaths.Runs + "broken.json"] = "{\"schemaVersion\":\"1.0\",\"kind\":\"run\"}\n"u8.ToArray();
        history.Files[HistoryPaths.Shard(B)] = "{\"schemaVersion\":\"1.0\",\"kind\":\"shard\",\"entries\":[{}]}\n"u8.ToArray();

        HistoryView view = await history.ViewAsync();

        Assert.Equal(2, view.SkippedFiles);
        Assert.Equal(3, HistoryTotals.Compute(view, [], 1).SkippedFiles);
    }

    /// <summary>
    /// Writes <c>samples/stats/history/</c>: two environments, an alias, retention already applied
    /// (three runs pruned, one folded, two pending), three change files folded and two on the branch.
    /// Run it after a change to the format, then check the hand-counted totals above still hold.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task RegenerateStatsHistory()
    {
        // Every name carries the marker zq7, so stats' end-to-end privacy test (Spec 083 §12.2) can
        // look for it in the output. The counts don't depend on names.
        const string MarkedA = "fqn:Zq7Shop.Tests.Zq7CartTests.Zq7AddsItem";
        const string MarkedB = "fqn:Zq7Shop.Tests.Zq7CartTests.Zq7RemovesItem";
        const string MarkedFp = "fp:zq7-3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93";
        const string MarkedLinux = "linux-x64-zq7/test-zq7";
        const string MarkedWindows = "windows-x64-zq7/test-zq7";

        var history = new TestHistory { Repository = "zq7-org/zq7-shop", Branch = "main-zq7" };
        history.Add(Day(0), MarkedLinux, [], Pass(MarkedA), Pass(MarkedB));
        history.Add(Day(1), MarkedWindows, [], Fail(MarkedA), Pass(MarkedB));
        history.Add(Day(2), MarkedLinux, [], Flaky(MarkedB));
        history.Add(Day(40), MarkedLinux, [Alias(MarkedA, MarkedFp)], Pass(MarkedFp), Pass(MarkedB));
        history.AddChange(Day(1), Finding("XP001", 2, 1), Finding("XP003", 1));
        history.AddChange(Day(2), Finding("XP003", 0, 1));
        history.AddChange(Day(3));
        await history.CompactAsync(After(Day(40)), retainDays: 30);

        history.Add(Day(41), MarkedWindows, [], Pass(MarkedFp), Fail(MarkedB));
        history.Add(Day(41.5), MarkedLinux, [], Pass(MarkedFp));
        history.AddChange(Day(40.5), Finding("XP009", 1));
        history.AddChange(Day(41), Finding("XP001", 0, 2));

        if (Directory.Exists(Fixture))
            Directory.Delete(Fixture, recursive: true);
        foreach (KeyValuePair<string, byte[]> file in history.Files)
        {
            string path = Path.Combine(Fixture, file.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, file.Value, TestContext.Current.CancellationToken);
        }
    }

    // As stats reads (Spec 083 §4.3): the whole view, then every change file.
    private static async Task<StatsReport> TotalsAsync(IHistorySnapshot snapshot)
    {
        HistoryView view = await ViewAsync(snapshot);
        IReadOnlyList<string> paths = snapshot.List(HistoryPaths.Changes);
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> files = await snapshot.ReadManyAsync(paths, TestContext.Current.CancellationToken);
        HistoryRead<ChangeFile>[] reads = [.. paths.Select(p => HistoryJson.ReadChange(files[p], p))];

        Assert.Empty(view.Diagnostics);
        Assert.All(reads, r => Assert.True(r.IsValid));
        return HistoryTotals.Compute(view, [.. reads.Select(r => r.Value!)], 0);
    }
}
