// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.History.Serialization;
using Xping.History.Stores;

namespace Xping.History.Tests.Stores;

/// <summary>
/// What every <see cref="IHistoryStore"/> guarantees (Spec 006 §11). A store's tests derive from it
/// and create an empty store; Spec 026 runs it against the git store.
/// </summary>
public abstract class HistoryStoreContract
{
    private const string RunA = "runs/a.json";
    private const string RunB = "runs/b.json";
    private const string ShardA = "stats/tests/0a.json";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An empty store: no history.</summary>
    protected abstract Task<IHistoryStore> CreateAsync();

    /// <summary>How many atomic changes (commits, for git) the store has taken so far.</summary>
    protected abstract Task<int> ChangesAsync(IHistoryStore store);

    [Fact]
    public async Task ABatchAppendIsOneCommit()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        int before = await ChangesAsync(store);

        IReadOnlyList<AppendResult> results = await store.AppendRunsAsync([new(RunB, Bytes("b")), new("runs/c.json", Bytes("c"))], Ct);

        Assert.Equal([AppendResult.Added, AppendResult.Added], results);
        Assert.Equal(before + 1, await ChangesAsync(store));
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal([RunA, RunB, "runs/c.json"], snapshot.List(HistoryPaths.Runs));
        Assert.Equal("c", await TextAsync(snapshot, "runs/c.json"));
    }

    [Fact]
    public async Task ABatchAppendReportsExistingPathsAsAlreadyExists()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("first"), Ct);

        IReadOnlyList<AppendResult> results = await store.AppendRunsAsync([new(RunB, Bytes("b")), new(RunA, Bytes("second"))], Ct);

        Assert.Equal([AppendResult.Added, AppendResult.AlreadyExists], results);
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal("first", await TextAsync(snapshot, RunA));
        Assert.Equal("b", await TextAsync(snapshot, RunB));
    }

    [Fact]
    public async Task ABatchOfExistingPathsWritesNothing()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        int before = await ChangesAsync(store);

        IReadOnlyList<AppendResult> results = await store.AppendRunsAsync([new(RunA, Bytes("again"))], Ct);

        Assert.Equal([AppendResult.AlreadyExists], results);
        Assert.Equal(before, await ChangesAsync(store));
    }

    [Fact]
    public async Task ADuplicatePathInOneBatchIsRefused()
    {
        IHistoryStore store = await CreateAsync();

        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.AppendRunsAsync([new(RunA, Bytes("a")), new(RunA, Bytes("b"))], Ct));

        Assert.Null(await store.OpenAsync(Ct));
    }

    [Fact]
    public async Task ABatchOverTheFileLimitIsRefused()
    {
        IHistoryStore store = await CreateAsync();
        KeyValuePair<string, ReadOnlyMemory<byte>>[] files =
            [.. Enumerable.Range(0, AppendLimits.MaxFiles + 1).Select(i => new KeyValuePair<string, ReadOnlyMemory<byte>>($"runs/{i}.json", Bytes("x")))];

        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.AppendRunsAsync(files, Ct));

        Assert.Null(await store.OpenAsync(Ct));
    }

    [Fact]
    public async Task AnEmptyStoreHasNoHistory()
    {
        IHistoryStore store = await CreateAsync();

        Assert.Null(await store.OpenAsync(Ct));
    }

    [Fact]
    public async Task TheFirstAppendCreatesMeta()
    {
        IHistoryStore store = await CreateAsync();

        Assert.Equal(AppendResult.Added, await store.AppendRunAsync(RunA, Bytes("a"), Ct));

        IHistorySnapshot snapshot = await OpenAsync(store);
        ReadOnlyMemory<byte>? meta = await snapshot.ReadAsync(HistoryPaths.Meta, Ct);
        Assert.NotNull(meta);
        Assert.True(HistoryJson.ReadMeta(meta.Value, HistoryPaths.Meta).IsValid);
        Assert.Equal([HistoryPaths.Meta, RunA], [.. snapshot.List("")]);
    }

    [Fact]
    public async Task TheSecondAppendKeepsMeta()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        ReadOnlyMemory<byte> before = (await (await OpenAsync(store)).ReadAsync(HistoryPaths.Meta, Ct))!.Value;

        await store.AppendRunAsync(RunB, Bytes("b"), Ct);

        ReadOnlyMemory<byte> after = (await (await OpenAsync(store)).ReadAsync(HistoryPaths.Meta, Ct))!.Value;
        Assert.Equal(before.ToArray(), after.ToArray());
    }

    [Fact]
    public async Task AppendNeverOverwrites()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("first"), Ct);

        Assert.Equal(AppendResult.AlreadyExists, await store.AppendRunAsync(RunA, Bytes("second"), Ct));
        Assert.Equal(AppendResult.AlreadyExists, await store.AppendRunAsync(RunA, Bytes("first"), Ct));

        Assert.Equal("first", await TextAsync(await OpenAsync(store), RunA));
    }

    [Theory]
    [InlineData("meta.json")]
    [InlineData("stats/state.json")]
    [InlineData("stats/tests/0a.json")]
    [InlineData("runs/")]
    [InlineData("runs")]
    [InlineData("README.md")]
    [InlineData("runs/../meta.json")]
    [InlineData("runs/./a.json")]
    [InlineData("runs//a.json")]
    [InlineData("runs\\a.json")]
    [InlineData("/runs/a.json")]
    [InlineData("")]
    [InlineData("changes/")]
    [InlineData("changes/ab")]
    [InlineData("changes/a.json")]
    [InlineData("changes/AB/a.json")]
    [InlineData("changes/abc/a.json")]
    [InlineData("changes/ab/c/d.json")]
    [InlineData("changes/ab/../../meta.json")]
    [InlineData("changes/zz/a.json")]
    public async Task AppendOutsideRunsAndChangesIsRefused(string path)
    {
        IHistoryStore store = await CreateAsync();

        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.AppendRunAsync(path, Bytes("x"), Ct));

        Assert.Null(await store.OpenAsync(Ct));
    }

    [Fact]
    public async Task AChangeFileIsAppendedWithTheRuns()
    {
        IHistoryStore store = await CreateAsync();
        const string Change = "changes/3f/3f2b9c1e8d4a4f6b9a0c2e7d5b1f8a93c4d5e6f7.json";

        IReadOnlyList<AppendResult> results = await store.AppendRunsAsync(
            [new(RunA, Bytes("a")), new(RunB, Bytes("b")), new(Change, Bytes("change"))], Ct);

        Assert.Equal([AppendResult.Added, AppendResult.Added, AppendResult.Added], results);
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal([Change], snapshot.List(HistoryPaths.Changes));
        Assert.Equal("change", await TextAsync(snapshot, Change));
        Assert.Equal([RunA, RunB], snapshot.List(HistoryPaths.Runs));

        // A change file is never overwritten: a second job of the same commit gets AlreadyExists.
        Assert.Equal(
            [AppendResult.Added, AppendResult.AlreadyExists],
            await store.AppendRunsAsync([new("runs/c.json", Bytes("c")), new(Change, Bytes("other"))], Ct));
        Assert.Equal("change", await TextAsync(await OpenAsync(store), Change));
    }

    [Fact]
    public async Task ACompactionCanDeleteAChangeFileItFolded()
    {
        IHistoryStore store = await CreateAsync();
        const string Old = "changes/0a/0a00000000000000000000000000000000000000.json";
        const string Recent = "changes/0b/0b00000000000000000000000000000000000000.json";
        await store.AppendRunsAsync([new(RunA, Bytes("a")), new(Old, Bytes("old")), new(Recent, Bytes("recent"))], Ct);

        CompactResult result = await store.CommitCompactionAsync(
            await OpenAsync(store), Changes((HistoryPaths.State, "s"), (Old, null), ("changes/0c/missing.json", null)), Ct);

        Assert.Equal(CompactResult.Committed, result);
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal([Recent], snapshot.List(HistoryPaths.Changes));
        Assert.Equal([RunA], snapshot.List(HistoryPaths.Runs));
        Assert.Equal("s", await TextAsync(snapshot, HistoryPaths.State));
    }

    [Fact]
    public async Task AppendInASubfolderOfRunsIsRefused()
    {
        IHistoryStore store = await CreateAsync();
        Assert.Equal(AppendResult.Added, await store.AppendRunAsync("runs/a", Bytes("leaf"), Ct));

        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.AppendRunAsync("runs/a/b.json", Bytes("x"), Ct));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.AppendRunsAsync(
            [new("runs/c", Bytes("x")), new("runs/c/d.json", Bytes("y"))], Ct));

        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal("leaf", await TextAsync(snapshot, "runs/a"));
        Assert.Null(await snapshot.ReadAsync("runs/c", Ct));
    }

    [Fact]
    public async Task ConcurrentAppendsAllLand()
    {
        IHistoryStore store = await CreateAsync();
        string[] paths = [.. Enumerable.Range(0, 32).Select(i => $"runs/{i:D2}.json")];

        AppendResult[] results = await Task.WhenAll(paths.Select(p => Task.Run(() => store.AppendRunAsync(p, Bytes(p), Ct), Ct)));

        Assert.All(results, r => Assert.Equal(AppendResult.Added, r));
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal(paths, snapshot.List(HistoryPaths.Runs));
        foreach (string path in paths)
            Assert.Equal(path, await TextAsync(snapshot, path));
    }

    [Fact]
    public async Task ASnapshotDoesNotSeeLaterChanges()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        IHistorySnapshot before = await OpenAsync(store);

        await store.AppendRunAsync(RunB, Bytes("b"), Ct);
        IHistorySnapshot middle = await OpenAsync(store);
        Assert.Equal(CompactResult.Committed, await store.CommitCompactionAsync(middle, Changes((ShardA, "shard"), (RunA, null)), Ct));

        Assert.Equal([RunA], before.List(HistoryPaths.Runs));
        Assert.Empty(before.List("stats/"));
        Assert.Equal("a", await TextAsync(before, RunA));
        Assert.Null(await before.ReadAsync(RunB, Ct));
        Assert.Null(await before.ReadAsync(ShardA, Ct));
        Assert.Equal([RunA], [.. (await before.ReadManyAsync([RunA, RunB, ShardA], Ct)).Keys]);

        IHistorySnapshot after = await OpenAsync(store);
        Assert.Equal([RunB], after.List(HistoryPaths.Runs));
        Assert.Equal("shard", await TextAsync(after, ShardA));
        Assert.NotEqual(before.Version, after.Version);
    }

    [Fact]
    public async Task ReadManyMatchesReadAsync()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        await store.AppendRunAsync(RunB, Bytes("bb"), Ct);
        await store.CommitCompactionAsync(await OpenAsync(store), Changes((ShardA, "shard"), (HistoryPaths.State, "state")), Ct);
        IHistorySnapshot snapshot = await OpenAsync(store);
        string[] paths = [HistoryPaths.Meta, RunA, RunB, ShardA, HistoryPaths.State, "runs/missing.json"];

        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> many = await snapshot.ReadManyAsync(paths, Ct);

        Assert.Equal(paths.SkipLast(1).Order(StringComparer.Ordinal), many.Keys.Order(StringComparer.Ordinal));
        foreach (string path in paths)
        {
            ReadOnlyMemory<byte>? one = await snapshot.ReadAsync(path, Ct);
            Assert.Equal(one.HasValue, many.ContainsKey(path));
            if (one is { } content)
                Assert.Equal(content.ToArray(), many[path].ToArray());
        }
    }

    [Fact]
    public async Task ACompactionWritesAndDeletesStatsAndDeletesRuns()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        await store.CommitCompactionAsync(await OpenAsync(store), Changes((ShardA, "shard"), (HistoryPaths.State, "1")), Ct);

        CompactResult result = await store.CommitCompactionAsync(
            await OpenAsync(store), Changes((ShardA, null), (HistoryPaths.State, "2"), (RunA, null)), Ct);

        Assert.Equal(CompactResult.Committed, result);
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal([HistoryPaths.State], snapshot.List("stats/"));
        Assert.Equal("2", await TextAsync(snapshot, HistoryPaths.State));
        Assert.Empty(snapshot.List(HistoryPaths.Runs));
        Assert.NotNull(await snapshot.ReadAsync(HistoryPaths.Meta, Ct));
    }

    [Fact]
    public async Task ACompactionAfterAnotherConflicts()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        await store.AppendRunAsync(RunB, Bytes("b"), Ct);
        IHistorySnapshot first = await OpenAsync(store);
        IHistorySnapshot second = await OpenAsync(store);

        Assert.Equal(CompactResult.Committed, await store.CommitCompactionAsync(first, Changes((HistoryPaths.State, "first"), (RunA, null)), Ct));
        CompactResult result = await store.CommitCompactionAsync(
            second, Changes((HistoryPaths.State, "second"), (ShardA, "second"), (RunB, null)), Ct);

        Assert.Equal(CompactResult.Conflict, result);
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal("first", await TextAsync(snapshot, HistoryPaths.State));
        Assert.Null(await snapshot.ReadAsync(ShardA, Ct));
        Assert.Equal([RunB], snapshot.List(HistoryPaths.Runs));
    }

    [Fact]
    public async Task ACompactionConflictsWhenAStatsFileIsDeletedMeanwhile()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        await store.CommitCompactionAsync(await OpenAsync(store), Changes((ShardA, "shard"), (HistoryPaths.State, "1")), Ct);
        IHistorySnapshot stale = await OpenAsync(store);
        await store.CommitCompactionAsync(await OpenAsync(store), Changes((ShardA, null)), Ct);

        Assert.Equal(CompactResult.Conflict, await store.CommitCompactionAsync(stale, Changes((HistoryPaths.State, "2")), Ct));
        Assert.Equal("1", await TextAsync(await OpenAsync(store), HistoryPaths.State));
    }

    [Fact]
    public async Task ACompactionKeepsRunsAppendedMeanwhile()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        IHistorySnapshot basedOn = await OpenAsync(store);
        await store.AppendRunAsync(RunB, Bytes("b"), Ct);

        CompactResult result = await store.CommitCompactionAsync(basedOn, Changes((HistoryPaths.State, "s"), (RunA, null)), Ct);

        Assert.Equal(CompactResult.Committed, result);
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal([RunB], snapshot.List(HistoryPaths.Runs));
        Assert.Equal("b", await TextAsync(snapshot, RunB));
    }

    [Theory]
    [InlineData("runs/a.json", "edited")]
    [InlineData("runs/new.json", "new")]
    [InlineData("meta.json", null)]
    [InlineData("meta.json", "meta")]
    [InlineData("README.md", "readme")]
    [InlineData("stats", "x")]
    [InlineData("stats/../meta.json", "x")]
    [InlineData("stats/../runs/a.json", null)]
    [InlineData("changes/0a/0a00000000000000000000000000000000000000.json", "edited")]
    public async Task ACompactionCannotWriteRuns(string path, string? content)
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        IHistorySnapshot basedOn = await OpenAsync(store);

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => store.CommitCompactionAsync(basedOn, Changes((HistoryPaths.State, "s"), (path, content)), Ct));

        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal("a", await TextAsync(snapshot, RunA));
        Assert.Empty(snapshot.List("stats/"));
    }

    [Fact]
    public async Task DeletingAMissingRunIsFine()
    {
        IHistoryStore store = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);

        CompactResult result = await store.CommitCompactionAsync(
            await OpenAsync(store), Changes((HistoryPaths.State, "s"), ("runs/missing.json", null), (ShardA, null)), Ct);

        Assert.Equal(CompactResult.Committed, result);
        IHistorySnapshot snapshot = await OpenAsync(store);
        Assert.Equal([RunA], snapshot.List(HistoryPaths.Runs));
        Assert.Equal("s", await TextAsync(snapshot, HistoryPaths.State));
    }

    [Fact]
    public async Task ASnapshotFromAnotherStoreIsRefused()
    {
        // Both stores get the same append, so a store that only compares versions can't tell them apart.
        IHistoryStore store = await CreateAsync();
        IHistoryStore other = await CreateAsync();
        await store.AppendRunAsync(RunA, Bytes("a"), Ct);
        await other.AppendRunAsync(RunA, Bytes("a"), Ct);
        IHistorySnapshot foreign = await OpenAsync(other);

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.CommitCompactionAsync(foreign, Changes((HistoryPaths.State, "s")), Ct));
    }

    private static async Task<IHistorySnapshot> OpenAsync(IHistoryStore store) =>
        await store.OpenAsync(Ct) ?? throw new InvalidOperationException("The store has no history.");

    private static async Task<string?> TextAsync(IHistorySnapshot snapshot, string path) =>
        await snapshot.ReadAsync(path, Ct) is { } content ? Encoding.UTF8.GetString(content.Span) : null;

    private static ReadOnlyMemory<byte> Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static Dictionary<string, ReadOnlyMemory<byte>?> Changes(params (string Path, string? Content)[] changes) =>
        changes.ToDictionary(c => c.Path, c => c.Content is null ? null : (ReadOnlyMemory<byte>?)Bytes(c.Content), StringComparer.Ordinal);
}
