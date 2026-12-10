// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Compact;
using Xping.Core.Config;
using Xping.History.Fold;

namespace Xping.Cli.Tests.Compact;

/// <summary><c>compact</c>'s output lines and options (Spec 041 §4.3, §4.8, §11.1).</summary>
public sealed class CompactPipelineTests
{
    private static readonly DateTimeOffset Cutoff = new(2026, 9, 3, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PrunedBefore = new(2026, 8, 1, 3, 0, 0, TimeSpan.Zero);

    private static CompactSummary Summary(
        int folded = 58, int written = 41, int removed = 0, int pruned = 61, int changes = 0, params string[] dropped) =>
        new(folded, written, removed, pruned, Cutoff, 90, dropped, PrunedBefore, changes);

    [Fact]
    public void TheOutputLinesFollowThePlan()
    {
        Assert.Equal(
            [
                "Folded 58 runs into 41 stats shards.",
                "Deleted 61 runs started before 2026-09-03T03:00:00Z (retainDays 90).",
                "Dropped runs/a.json: started before 2026-08-01T03:00:00Z, which retention already passed.",
            ],
            Summary(dropped: "runs/a.json").Lines(dryRun: false));

        Assert.Equal(
            ["Folded 1 run into 1 stats shard; removed 2 empty shards."],
            Summary(folded: 1, written: 1, removed: 2, pruned: 0).Lines(dryRun: false));

        Assert.Equal(
            ["Deleted 1 run started before 2026-09-03T03:00:00Z (retainDays 90)."],
            Summary(folded: 0, written: 0, pruned: 1).Lines(dryRun: false));

        Assert.Equal(
            [
                "Deleted 1 run started before 2026-09-03T03:00:00Z (retainDays 90).",
                "Folded 12 change files into the change totals.",
            ],
            Summary(folded: 0, written: 0, pruned: 1, changes: 12).Lines(dryRun: false));

        Assert.Equal(
            ["Would fold 1 change file into the change totals.", "Dry run: nothing written."],
            Summary(folded: 0, written: 0, pruned: 0, changes: 1).Lines(dryRun: true));
    }

    [Fact]
    public void ADryRunSaysWould()
    {
        Assert.Equal(
            [
                "Would fold 58 runs into 41 stats shards.",
                "Would delete 61 runs started before 2026-09-03T03:00:00Z (retainDays 90).",
                "Would drop runs/a.json: started before 2026-08-01T03:00:00Z, which retention already passed.",
                "Dry run: nothing written.",
            ],
            Summary(dropped: "runs/a.json").Lines(dryRun: true));
    }

    [Fact]
    public void TheRetainDaysOptionWinsOverTheFile()
    {
        HistoryConfig history = XpingConfig.Default.History with { RetainDays = 30 };

        Assert.Equal(7, CompactPipeline.OptionsFor(history, retainDays: 7).RetainDays);
        Assert.Equal(30, CompactPipeline.OptionsFor(history, retainDays: null).RetainDays);
    }

    [Fact]
    public void TheWindowComesFromTheConfig()
    {
        HistoryOptions options = CompactPipeline.OptionsFor(XpingConfig.Default.History with { Window = 42 }, retainDays: null);

        Assert.Equal(42, options.Window);
        Assert.Equal("xping", options.Producer.Name);
    }
}
