// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.History.Fold;
using Xping.History.Model;
using Xping.Session.Models.Executions;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Fold;

public sealed class HistoryFoldTests
{
    private const string Key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";

    [Fact]
    public async Task FoldingInOrderIsAssociative()
    {
        string[] keys = [Key, "fqn:Acme.Shop.Tests.CartTests.RemovesItem", "fp:abc"];
        string[] environments = ["linux", "windows"];
        for (ulong seed = 1; seed <= 25; seed++)
        {
            var random = new Seeded(seed);
            var runs = new List<(DateTimeOffset StartedAt, string Environment, RunTest[] Tests)>();
            for (int i = 0; i < 12; i++)
            {
                DateTimeOffset startedAt = Day(i * 2 + random.Next(2));
                RunTest[] tests =
                [
                    .. keys.Where(_ => random.Next(4) > 0).Select(k => random.Next(4) switch
                    {
                        0 => Fail(k),
                        1 => Flaky(k, random.Next(100)),
                        _ => Pass(k, random.Next(100)),
                    }),
                ];
                runs.Add((startedAt, environments[random.Next(2)], tests));
            }

            int split = random.Next(1, runs.Count);
            DateTimeOffset lastOfA = runs.Take(split).Max(r => r.StartedAt);
            var once = new TestHistory();
            var twice = new TestHistory();
            foreach ((DateTimeOffset startedAt, string environment, RunTest[] tests) in runs)
            {
                once.Add(startedAt, environment, [], tests);
                twice.Add(startedAt, environment, [], tests);
            }

            // B is every run newer than A, each at least a day after A's last: the first compaction folds A only.
            CompactionPlan first = await twice.CompactAsync(After(lastOfA), window: 5);
            Assert.Equal(split, first.FoldedRuns.Count);
            await twice.CompactAsync(After(runs.Max(r => r.StartedAt)), window: 5);
            await once.CompactAsync(After(runs.Max(r => r.StartedAt)), window: 5);

            Assert.Equal(Texts(once.Entries), Texts(twice.Entries));
        }
    }

    [Fact]
    public async Task CountersMatchTheRuns()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(Key));
        history.Add(Day(1), Flaky(Key));
        history.Add(Day(2), Fail(Key));
        history.Add(Day(3), Pass(Key));
        history.Add(Day(4), Pass(Key, 12.5));

        await history.CompactAsync(After(Day(4)));

        StatsEntry entry = history.Entry(Key)!;
        Assert.Equal(5, entry.Runs);
        Assert.Equal(1, entry.FlakyRuns);
        Assert.Equal(1, entry.FinalFailures);
        Assert.Equal(2, entry.RunsSinceLastFailure);
        Assert.Equal(Day(0), entry.FirstSeen);
        Assert.Equal(Day(2), entry.LastFailure);
        Assert.Equal(
            [
                new WindowSample(Day(0), RunOutcome.Pass, 10, 1),
                new WindowSample(Day(1), RunOutcome.Flaky, 20, 2, HistoryModels.Signature),
                new WindowSample(Day(2), RunOutcome.Fail, null, 1, HistoryModels.Signature),
                new WindowSample(Day(3), RunOutcome.Pass, 10, 1),
                new WindowSample(Day(4), RunOutcome.Pass, 12.5, 1),
            ],
            entry.Window);
    }

    [Fact]
    public async Task TheWindowKeepsTheNewestN()
    {
        var history = new TestHistory();
        for (int day = 0; day < 5; day++)
            history.Add(Day(day), Pass(Key, day));

        await history.CompactAsync(After(Day(4)), window: 3);

        StatsEntry entry = history.Entry(Key)!;
        Assert.Equal(5, entry.Runs);
        Assert.Equal([Day(2), Day(3), Day(4)], entry.Window.Select(s => s.StartedAt));
    }

    [Fact]
    public void SampleOrderDoesNotDependOnReadOrder()
    {
        FailureSignature other = HistoryModels.Signature with { Site = FailureSite.TestSetup };
        WindowSample[] samples =
        [
            new(Day(1), RunOutcome.Pass, 10, 1),
            new(Day(1), RunOutcome.Pass, null, 1),
            new(Day(1), RunOutcome.Flaky, 10, 2, HistoryModels.Signature),
            new(Day(1), RunOutcome.Fail, null, 1, HistoryModels.Signature),
            new(Day(1), RunOutcome.Fail, null, 1, other),
            new(Day(0), RunOutcome.Pass, 10, 1),
        ];

        string? expected = null;
        foreach (WindowSample[] order in Permutations(samples))
        {
            StatsEntry entry = HistoryFold.Start(Key, Env, null, order[0]);
            foreach (WindowSample sample in order.Skip(1))
                entry = HistoryFold.Fold(entry, sample, 4);

            string text = Text(entry);
            expected ??= text;
            Assert.Equal(expected, text);
        }
    }

    [Fact]
    public void ALatePassAfterTheLastFailureCounts()
    {
        StatsEntry entry = Entry(
            new WindowSample(Day(1), RunOutcome.Fail, null, 1),
            new WindowSample(Day(3), RunOutcome.Pass, 10, 1));
        Assert.Equal(1, entry.RunsSinceLastFailure);

        StatsEntry afterFailure = HistoryFold.Fold(entry, new WindowSample(Day(2), RunOutcome.Pass, 10, 1), 100);
        StatsEntry beforeFailure = HistoryFold.Fold(entry, new WindowSample(Day(0), RunOutcome.Pass, 10, 1), 100);

        Assert.Equal(2, afterFailure.RunsSinceLastFailure);
        Assert.Equal(1, beforeFailure.RunsSinceLastFailure);
        Assert.Equal(3, beforeFailure.Runs);
        Assert.Equal(Day(0), beforeFailure.FirstSeen);
    }

    [Fact]
    public void ALateFailureMovesLastFailure()
    {
        StatsEntry entry = Entry(
            new WindowSample(Day(1), RunOutcome.Pass, 10, 1),
            new WindowSample(Day(2), RunOutcome.Fail, null, 1),
            new WindowSample(Day(3), RunOutcome.Pass, 10, 1),
            new WindowSample(Day(4), RunOutcome.Pass, 10, 1),
            new WindowSample(Day(5), RunOutcome.Pass, 10, 1));
        Assert.Equal(3, entry.RunsSinceLastFailure);

        StatsEntry late = HistoryFold.Fold(entry, new WindowSample(Day(3.5), RunOutcome.Flaky, 10, 2), 100);
        StatsEntry older = HistoryFold.Fold(entry, new WindowSample(Day(1.5), RunOutcome.Fail, null, 1), 100);

        Assert.Equal(Day(3.5), late.LastFailure);
        Assert.Equal(2, late.RunsSinceLastFailure);
        Assert.Equal(1, late.FlakyRuns);
        Assert.Equal(Day(2), older.LastFailure);
        Assert.Equal(3, older.RunsSinceLastFailure);
        Assert.Equal(2, older.FinalFailures);
    }

    [Fact]
    public void ALateFailureOlderThanTheWindowGivesALowerBound()
    {
        StatsEntry entry = HistoryFold.Start(Key, Env, null, new WindowSample(Day(1), RunOutcome.Pass, 10, 1));
        for (int day = 2; day <= 10; day++)
            entry = HistoryFold.Fold(entry, new WindowSample(Day(day), RunOutcome.Pass, 10, 1), 3);
        Assert.Equal(10, entry.RunsSinceLastFailure);

        StatsEntry late = HistoryFold.Fold(entry, new WindowSample(Day(0), RunOutcome.Fail, null, 1), 3);

        Assert.Equal(11, late.Runs);
        Assert.Equal(Day(0), late.LastFailure);
        Assert.Equal(3, late.RunsSinceLastFailure);
        Assert.Equal([Day(8), Day(9), Day(10)], late.Window.Select(s => s.StartedAt));
    }

    [Fact]
    public void MergingEntriesWithoutFailuresSumsRuns()
    {
        StatsEntry a = Entry(new WindowSample(Day(1), RunOutcome.Pass, 10, 1), new WindowSample(Day(3), RunOutcome.Pass, 10, 1));
        StatsEntry b = Entry(new WindowSample(Day(2), RunOutcome.Pass, 10, 1));

        StatsEntry merged = HistoryFold.Merge(a, b, 2);

        Assert.Equal(3, merged.Runs);
        Assert.Equal(3, merged.RunsSinceLastFailure);
        Assert.Null(merged.LastFailure);
        Assert.Equal(Day(1), merged.FirstSeen);
        Assert.Equal([Day(2), Day(3)], merged.Window.Select(s => s.StartedAt));
    }

    [Fact]
    public void MergingIsExactWhenTheOtherEntryIsAllAfterOrAllBefore()
    {
        WindowSample[] before =
        [
            new(Day(1), RunOutcome.Pass, 10, 1),
            new(Day(2), RunOutcome.Fail, null, 1),
            new(Day(3), RunOutcome.Pass, 10, 1),
        ];
        WindowSample[] after =
        [
            new(Day(4), RunOutcome.Pass, 10, 1),
            new(Day(5), RunOutcome.Flaky, 10, 2),
            new(Day(6), RunOutcome.Pass, 10, 1),
            new(Day(7), RunOutcome.Pass, 10, 1),
        ];
        WindowSample[] passesAfter = [new(Day(8), RunOutcome.Pass, 10, 1), new(Day(9), RunOutcome.Pass, 10, 1)];

        // Whichever side failed last, the merge equals folding every sample into one entry.
        AssertMergeExact(before, after);
        AssertMergeExact(after, before);
        AssertMergeExact(before, passesAfter);
        AssertMergeExact(passesAfter, before);
    }

    private static void AssertMergeExact(WindowSample[] into, WindowSample[] other)
    {
        StatsEntry merged = HistoryFold.Merge(Entry(into), Entry(other), 100);
        StatsEntry folded = Entry([.. into.Concat(other).Order(HistoryFold.SampleOrder)]);
        Assert.Equal(Text(folded), Text(merged));
    }

    private static StatsEntry Entry(params WindowSample[] samples)
    {
        StatsEntry entry = HistoryFold.Start(Key, Env, null, samples[0]);
        foreach (WindowSample sample in samples.Skip(1))
            entry = HistoryFold.Fold(entry, sample, 100);
        return entry;
    }

    private static IEnumerable<T[]> Permutations<T>(T[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (int i = 0; i < items.Length; i++)
        {
            T[] rest = [.. items.Take(i), .. items.Skip(i + 1)];
            foreach (T[] permutation in Permutations(rest))
                yield return [items[i], .. permutation];
        }
    }
}
