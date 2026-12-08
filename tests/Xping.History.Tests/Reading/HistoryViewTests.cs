// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.History.Reading;
using Xping.History.Tests.Fold;
using Xping.Session.Identity;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Reading;

public sealed class HistoryViewTests
{
    private const string Fp1 = "fp:11111111-1111-1111-1111-111111111111";

    [Fact]
    public async Task TheViewUsesTheConfiguredWindow()
    {
        const string key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
        var history = new TestHistory();
        for (int day = 0; day < 5; day++)
            history.Add(Day(day), Pass(key));
        await history.CompactAsync(After(Day(4)), window: 5);
        history.Add(Day(5), Pass(key));

        HistoryView smaller = await history.ViewAsync(window: 3);
        HistoryView larger = await history.ViewAsync(window: 10);

        Assert.Equal([Day(3), Day(4), Day(5)], smaller.Find(key, Env, null)!.Window.Select(s => s.StartedAt));
        Assert.Equal(6, larger.Find(key, Env, null)!.Window.Count);

        // The view equals what the next compaction writes.
        await history.CompactAsync(After(Day(5)), window: 3);
        Assert.Equal(Texts(smaller.Entries), Texts(history.Entries));
    }

    [Fact]
    public async Task TheViewFoldsPendingRuns()
    {
        const string key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
        var history = new TestHistory();
        history.Add(Day(0), Pass(key));
        await history.CompactAsync(After(Day(0)));

        // Pushed by record a minute ago: inside the settle time, but check sees it.
        history.Add(Day(2), Fail(key));
        HistoryView view = await history.ViewAsync();

        StatsEntry entry = view.Find(key, Env, null)!;
        Assert.Equal(2, entry.Runs);
        Assert.Equal(1, entry.FinalFailures);
        Assert.Equal(0, entry.RunsSinceLastFailure);
        Assert.Empty(view.Diagnostics);
    }

    [Fact]
    public async Task TheViewLoadsOnlyRequestedShardsAndAliasSources()
    {
        (string a, string b) = HistoryCompactionTests.KeysInTwoShards();
        var history = new TestHistory();
        history.Add(Day(0), Pass(a), Pass(b));
        await history.CompactAsync(After(Day(0)));

        MemorySnapshot snapshot = history.Snapshot();
        HistoryView onlyB = await ViewAsync(snapshot, declarationKeys: [b]);

        Assert.Single(snapshot.Batches);
        Assert.DoesNotContain(HistoryPaths.Shard(a), snapshot.Batches.SelectMany(p => p));
        Assert.Equal([b], onlyB.Entries.Select(e => e.Key));

        // A pending alias merges a's history into the fingerprint: a's shard is read too.
        history.Add(Day(1), Env, [Alias(a, Fp1)], Pass(Fp1));
        snapshot = history.Snapshot();
        HistoryView fingerprint = await ViewAsync(snapshot, declarationKeys: [Fp1]);

        Assert.Contains(HistoryPaths.Shard(a), snapshot.Batches.SelectMany(p => p));
        Assert.Equal([Fp1], fingerprint.Entries.Select(e => e.Key));
        Assert.Equal(2, fingerprint.Entries[0].Runs);
    }

    [Fact]
    public async Task TheHeadShardsAndPendingRunsAreReadInOneBatch()
    {
        const string key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
        var history = new TestHistory();
        string folded = history.Add(Day(0), Pass(key));
        await history.CompactAsync(After(Day(0)));
        string pending = history.Add(Day(2), Fail(key));

        MemorySnapshot snapshot = history.Snapshot();
        HistoryView view = await ViewAsync(snapshot, declarationKeys: [key]);

        IReadOnlyList<string> batch = Assert.Single(snapshot.Batches);
        Assert.Equal([HistoryPaths.Meta, HistoryPaths.State, HistoryPaths.Shard(key), pending], batch);
        Assert.DoesNotContain(folded, batch);
        Assert.Equal(2, view.Find(key, Env, null)!.Runs);
    }

    [Fact]
    public async Task AForgedFoldMarkerCannotHideAPendingRun()
    {
        const string key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
        var history = new TestHistory();
        history.Add(Day(0), Pass(key));
        await history.CompactAsync(After(Day(0)));
        string pending = history.Add(Day(2), Fail(key));
        history.Files[HistoryPaths.FoldMarker(pending)] = [];

        MemorySnapshot snapshot = history.Snapshot();
        HistoryView view = await ViewAsync(snapshot);

        // state.folded decides: the hidden run costs one more batch, and still counts.
        Assert.Equal(2, snapshot.Batches.Count);
        Assert.Equal([pending], snapshot.Batches[1]);
        Assert.Equal(1, view.Find(key, Env, null)!.FinalFailures);
    }

    [Fact]
    public async Task AMissingFoldMarkerOnlyCostsARead()
    {
        const string key = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
        var history = new TestHistory();
        string folded = history.Add(Day(0), Pass(key));
        await history.CompactAsync(After(Day(0)));
        Assert.True(history.Files.Remove(HistoryPaths.FoldMarker(folded)));

        MemorySnapshot snapshot = history.Snapshot();
        HistoryView view = await ViewAsync(snapshot);

        // Read with the batch, then ignored: it is in state.folded, so it isn't counted twice.
        Assert.Contains(folded, Assert.Single(snapshot.Batches));
        Assert.Equal(1, view.Find(key, Env, null)!.Runs);
    }

    [Fact]
    public async Task ReadingEqualsCompactingThenReading()
    {
        string[] keys = ["fqn:Acme.Shop.Tests.CartTests.AddsItem", "fqn:Acme.Shop.Tests.CartTests.RemovesItem", "fp:abc"];
        var random = new Seeded(7);
        var history = new TestHistory();
        for (int i = 0; i < 30; i++)
        {
            RunTest[] tests =
            [
                .. keys.Where(_ => random.Next(3) > 0).Select(k => random.Next(5) switch
                {
                    0 => Fail(k),
                    1 => Flaky(k, random.Next(50)),
                    _ => Pass(k, random.Next(50)),
                }),
            ];
            history.Add(Day(i / 3.0), random.Next(2) == 0 ? Env : "windows", [], tests);
            if (i == 12)
                await history.CompactAsync(After(Day(2)), window: 7);
        }

        HistoryView before = await history.ViewAsync(window: 7);
        await history.CompactAsync(After(Day(10)), window: 7);
        HistoryView after = await history.ViewAsync(window: 7);

        Assert.Equal(Texts(before.Entries), Texts(after.Entries));
        Assert.Equal(Texts(history.Entries), Texts(after.Entries));
        Assert.Equal(
            new HistoryBaselines(before, "main").ForDeclaration(keys).Select(Describe),
            new HistoryBaselines(after, "main").ForDeclaration(keys).Select(Describe));
    }

    [Fact]
    public async Task AnInvalidStateMeansNoHistory()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass("fqn:N.C.M"));
        await history.CompactAsync(After(Day(0)));
        history.Files[HistoryPaths.State] = Encoding.UTF8.GetBytes("{}");

        HistoryView view = await history.ViewAsync();

        Assert.Empty(view.Entries);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, Assert.Single(view.Diagnostics).Code);
    }

    [Fact]
    public async Task ANewerMajorRunMakesTheHistoryUnavailable()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass("fqn:N.C.M"));
        history.Files[HistoryPaths.Runs + "newer.json"] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"2.0\",\"kind\":\"run\"}");

        HistoryView view = await history.ViewAsync();

        Assert.Empty(view.Entries);
        Assert.Equal(DiagnosticCodes.HistoryVersionUnsupported, Assert.Single(view.Diagnostics).Code);
    }

    [Fact]
    public async Task HistoryBaselinesAnswersFindAndForDeclaration()
    {
        const string declaration = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
        string withCase = declaration + "#1";
        var history = new TestHistory();
        history.Add(Day(0), Env, [], Pass(declaration), Pass(withCase, target: "net8.0"), Pass("fqn:Other.T.M"));
        history.Add(Day(1), "windows", [], Fail(withCase));
        var baselines = new HistoryBaselines(await history.ViewAsync(), "main");

        TestBaseline found = baselines.Find(withCase, "windows", null)!;
        Assert.Equal((1, 1, 0, (DateTimeOffset?)Day(1)), (found.Runs, found.FinalFailures, found.RunsSinceLastFailure, found.LastFailure));
        BaselineSample sample = Assert.Single(found.Window);
        Assert.Equal(new BaselineSample(RunOutcome.Fail, null, 1, HistoryModels.Signature), sample);
        Assert.Null(baselines.Find(withCase, Env, null));

        Assert.Equal(
            [(declaration, Env, null), (withCase, Env, "net8.0"), (withCase, "windows", null)],
            baselines.ForDeclaration([IdentityKeys.DeclarationKey(withCase)]).Select(b => (b.TestKey, b.EnvironmentKey, b.Target)));
    }

    [Fact]
    public void HistoryBaselinesReportsTheBranch() =>
        Assert.Equal("main", new HistoryBaselines(HistoryView.Empty, "main").Branch);

    [Fact]
    public async Task AnUnloadedKeyHasNoHistory()
    {
        (string a, string b) = HistoryCompactionTests.KeysInTwoShards();
        var history = new TestHistory();
        history.Add(Day(0), Pass(a), Pass(b));
        await history.CompactAsync(After(Day(0)));

        var baselines = new HistoryBaselines(await history.ViewAsync(declarationKeys: [a]), "main");

        Assert.NotNull(baselines.Find(a, Env, null));
        Assert.Null(baselines.Find(b, Env, null));
        Assert.Empty(baselines.ForDeclaration([b]));
    }

    private static string Describe(TestBaseline b) =>
        $"{b.TestKey}|{b.EnvironmentKey}|{b.Target}|{b.Runs}|{b.FlakyRuns}|{b.FinalFailures}|{b.RunsSinceLastFailure}|{b.FirstSeen:O}|{b.LastFailure:O}|"
        + string.Join(",", b.Window.Select(s => $"{s.Outcome}:{s.DurationMs}:{s.Attempts}:{s.Signature?.Hash}"));
}
