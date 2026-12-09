// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Git;
using Xping.History.Fold;
using Xping.History.Git;
using Xping.History.Git.Internals;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.History.Tests.Fold;
using Xping.History.Verification;

namespace Xping.History.Tests.Git;

/// <summary><see cref="GitHistoryLog"/> over real repositories (Spec 084 §13.2).</summary>
public sealed class GitHistoryLogTests : IAsyncDisposable
{
    private static readonly GitRunner Runner = new();

    private readonly GitFixture _fixture = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task TheChainIsFirstParentOldestFirst()
    {
        HistoryRemote remote = _fixture.Remote();
        string root = remote.SeedHistory(("runs/a.json", "{}"));
        string second = remote.Seed(("runs/b.json", "{}"));

        // A side commit off the root, merged in as the second parent: not on the chain.
        string tree = remote.Run("rev-parse", second + "^{tree}");
        string side = CommitTree(remote, tree, "side", root);
        string merge = CommitTree(remote, tree, "merge", second, side);
        remote.Run("update-ref", HistoryRemote.RefName, merge);
        string last = remote.Seed(("runs/c.json", "{}"));

        GitHistoryLog log = await FullLogAsync(remote);
        IReadOnlyList<HistoryCommit> chain = await log.ChainAsync(last, Ct);

        Assert.Equal(
            [new HistoryCommit(root, 0), new HistoryCommit(second, 1), new HistoryCommit(merge, 2), new HistoryCommit(last, 1)],
            chain);
        Assert.Equal([new HistoryCommit(root, 0), new HistoryCommit(second, 1)], await log.ChainAsync(second, Ct));
    }

    [Theory]
    [InlineData(HistoryBlobId.Sha1)]
    [InlineData(HistoryBlobId.Sha256)]
    public async Task BlobIdsMatchGit(string objectFormat)
    {
        string repo = Path.Combine(_fixture.Folder, objectFormat + ".git");
        Git(_fixture.Folder, null, "init", "--bare", "-q", "--object-format=" + objectFormat, repo);
        byte[] meta = HistoryJson.Write(HistoryModels.Meta());
        byte[] run = HistoryJson.Write(HistoryModels.Run());
        string tip = FastImport(repo, ("meta.json", meta), ("runs/r.json", run), ("README.md", "# team notes\n"u8.ToArray()));

        GitHistoryLog log = new(_fixture.Git, new GitHistoryClone(repo, tip), GitHistoryLimits.Default);
        IReadOnlyDictionary<string, string> files = await log.TreeAsync(tip, Ct);
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> blobs = await log.ReadBlobsAsync([.. files.Values], Ct);

        Assert.Equal(objectFormat, log.ObjectFormat);
        Assert.Equal(["meta.json", "runs/r.json"], files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(HistoryBlobId.Compute(meta, objectFormat), files["meta.json"]);
        Assert.Equal(HistoryBlobId.Compute(run, objectFormat), files["runs/r.json"]);
        Assert.Equal(meta, blobs[files["meta.json"]].ToArray());
        Assert.Equal(run, blobs[files["runs/r.json"]].ToArray());
    }

    [Fact]
    public async Task AReadOverTheTotalLimitIsUnreadable()
    {
        HistoryRemote remote = _fixture.Remote();
        string tip = remote.SeedHistory(("runs/a.json", "aaaaaaaa"), ("runs/b.json", "bbbbbbbb"));
        GitHistoryClone clone = (await _fixture.Store(remote, writable: false).FetchFullAsync(Ct))!;
        GitHistoryLog log = new(_fixture.Git, clone, new GitHistoryLimits { MaxReadBytes = 12 });
        IReadOnlyDictionary<string, string> files = await log.TreeAsync(tip, Ct);

        Assert.Equal("aaaaaaaa"u8.ToArray(), (await log.ReadBlobsAsync([files["runs/a.json"]], Ct))[files["runs/a.json"]].ToArray());
        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(
            () => log.ReadBlobsAsync([files["runs/a.json"], files["runs/b.json"]], Ct));

        Assert.Equal(HistoryStoreFailure.Unreadable, ex.Failure);
    }

    [Fact]
    public async Task ACommitOverTheLimitIsUnreadable()
    {
        HistoryRemote remote = _fixture.Remote();
        string root = remote.SeedHistory(("runs/a.json", "{}"));
        string tree = remote.Run("rev-parse", root + "^{tree}");
        string huge = CommitTree(remote, tree, new string('x', 4096), root);
        remote.Run("update-ref", HistoryRemote.RefName, huge);

        GitHistoryClone clone = (await _fixture.Store(remote, writable: false).FetchFullAsync(Ct))!;
        GitHistoryLog log = new(_fixture.Git, clone, new GitHistoryLimits { MaxCommitBytes = 1024 });

        Assert.Equal([new HistoryCommit(root, 0)], await log.ChainAsync(root, Ct));
        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => log.ChainAsync(huge, Ct));

        Assert.Equal(HistoryStoreFailure.Unreadable, ex.Failure);
        Assert.Contains(huge, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ParentsAreCountedAcrossBatches()
    {
        HistoryRemote remote = _fixture.Remote();
        string root = remote.SeedHistory(("runs/a.json", "{}"));
        string second = remote.Seed(("runs/b.json", "{}"));
        string last = remote.Seed(("runs/c.json", "{}"));

        GitHistoryClone clone = (await _fixture.Store(remote, writable: false).FetchFullAsync(Ct))!;
        GitHistoryLog log = new(_fixture.Git, clone, new GitHistoryLimits { MaxBatchBytes = 1 });

        Assert.Equal(
            [new HistoryCommit(root, 0), new HistoryCommit(second, 1), new HistoryCommit(last, 1)],
            await log.ChainAsync(last, Ct));
    }

    [Fact]
    public async Task TheVerifierPassesOnARealHistory()
    {
        HistoryRemote remote = _fixture.Remote();
        GitHistoryStore store = _fixture.Store(remote);
        TestHistory runs = new();
        DateTimeOffset start = GitFixture.Now.AddDays(-20);

        await AppendAsync(store, runs, start, TestHistory.Pass("fqn:A", 10), TestHistory.Fail("fqn:B"));
        await AppendAsync(store, runs, start.AddDays(1), TestHistory.Pass("fqn:A", 12), TestHistory.Flaky("fqn:B"));
        await CompactAsync(store, GitFixture.Now.AddDays(-10));
        await AppendAsync(store, runs, start.AddDays(12), TestHistory.Pass("fqn:A", 11));
        await CompactAsync(store, GitFixture.Now.AddMilliseconds(-0.5));
        await AppendAsync(store, runs, GitFixture.Now.AddMinutes(-5), TestHistory.Pass("fqn:C", 3));

        GitHistoryClone clone = (await _fixture.Store(remote, writable: false).FetchFullAsync(Ct))!;
        HistoryVerification verification = await HistoryVerifier.VerifyAsync(
            new GitHistoryLog(_fixture.Git, clone, GitHistoryLimits.Default), clone.Tip, null, GitFixture.Now, Ct);

        Assert.True(verification.Passed, string.Join("; ", verification.Mismatches.Select(m => m.Message)));
        Assert.Equal((6, 2, clone.Tip), (verification.Commits, verification.Compactions, verification.Verified));
        Assert.Equal(remote.Files().Length, verification.Files);
    }

    [Fact]
    public async Task RefreshFetchesOnlyNewCommits()
    {
        HistoryRemote remote = _fixture.Remote();
        string root = remote.SeedHistory(("runs/a.json", "a"));
        string second = remote.Seed(("runs/b.json", "b"));
        GitHistoryStore store = _fixture.Store(remote, writable: false);
        GitHistoryClone clone = (await store.FetchFullAsync(Ct))!;
        int before = Objects(clone.Path);

        string third = remote.Seed(("runs/c.json", "c"), ("runs/a.json", null));
        GitHistoryClone refreshed = (await store.RefreshFullAsync(clone, Ct))!;

        // The new commit, its trees and the one new blob: nothing the clone already held.
        int added = remote.TextOf("rev-list", "--objects", third, "^" + second).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.Equal((clone.Path, third), (refreshed.Path, refreshed.Tip));
        Assert.Equal(before + added, Objects(clone.Path));
        Assert.Equal(
            [new HistoryCommit(root, 0), new HistoryCommit(second, 1), new HistoryCommit(third, 1)],
            await new GitHistoryLog(_fixture.Git, refreshed, GitHistoryLimits.Default).ChainAsync(refreshed.Tip, Ct));
    }

    [Fact]
    public async Task APushFromTheCloneIsFastForwardOnly()
    {
        HistoryRemote remote = _fixture.Remote();
        remote.SeedHistory(("runs/a.json", "a"), ("README.md", "notes"));
        string bad = remote.Seed(("runs/a.json", "edited"), ("runs/x.json", "x"));
        GitHistoryStore store = _fixture.Store(remote);
        GitHistoryClone clone = (await store.FetchFullAsync(Ct))!;
        string good = Git(clone.Path, null, "rev-parse", bad + "~1");
        string original = Git(clone.Path, null, "rev-parse", good + ":runs/a.json");
        HistoryRollbackPlan plan = new(good, new Dictionary<string, string?> { ["runs/a.json"] = original, ["runs/x.json"] = null }, 1, 0, 0, 1);

        string rollback = await store.CommitRollbackAsync(clone, plan, Ct);
        string unrelated = Git(
            clone.Path, null, "-c", "user.name=Seed", "-c", "user.email=seed@example.com", "commit-tree", good + "^{tree}", "-p", good, "-m", "unrelated");

        await Assert.ThrowsAsync<ArgumentException>(() => store.PushFromCloneAsync(clone, unrelated, Ct));
        Assert.True(await store.PushFromCloneAsync(clone, rollback, Ct));
        Assert.Equal(rollback, remote.Tip());
        Assert.Equal(bad, remote.Run("rev-parse", rollback + "^"));
        Assert.Equal(remote.Run("rev-parse", good + "^{tree}"), remote.Run("rev-parse", rollback + "^{tree}"));
        Assert.Equal($"xping history repair: roll back to {good[..7]} [skip ci]", remote.Run("log", "-1", "--format=%s", rollback));

        // The clone's tip is behind the ref now: a second rollback on it is a lost race, never forced.
        string stale = await store.CommitRollbackAsync(clone, plan with { Paths = new Dictionary<string, string?> { ["runs/a.json"] = original } }, Ct);
        Assert.False(await store.PushFromCloneAsync(clone, stale, Ct));
        Assert.Equal(rollback, remote.Tip());
    }

    private static int Objects(string repo) =>
        Runner.Run(repo, ["cat-file", "--batch-all-objects", "--batch-check"], CancellationToken.None)
            .OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    private async Task<GitHistoryLog> FullLogAsync(HistoryRemote remote)
    {
        GitHistoryClone clone = (await _fixture.Store(remote, writable: false).FetchFullAsync(Ct))!;
        return new GitHistoryLog(_fixture.Git, clone, GitHistoryLimits.Default);
    }

    private static async Task AppendAsync(GitHistoryStore store, TestHistory runs, DateTimeOffset startedAt, params RunTest[] tests)
    {
        string path = runs.Add(startedAt, tests);
        await store.AppendRunAsync(path, runs.Files[path], Ct);
    }

    private static async Task CompactAsync(GitHistoryStore store, DateTimeOffset now)
    {
        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        CompactionPlan plan = await HistoryCompaction.PlanAsync(
            snapshot, new HistoryOptions { Producer = HistoryModels.Producer, Window = 100, RetainDays = 3650 }, now, Ct);
        Assert.False(plan.Refused);
        Assert.Equal(CompactResult.Committed, await store.CommitCompactionAsync(snapshot, plan.Changes(), Ct));
    }

    private static string CommitTree(HistoryRemote remote, string tree, string message, params string[] parents) =>
        remote.Run(
        [
            "-c", "user.name=Seed", "-c", "user.email=seed@example.com", "commit-tree", tree, "-m", message,
            .. parents.SelectMany(p => new[] { "-p", p }),
        ]);

    private static string FastImport(string repo, params (string Path, byte[] Content)[] files)
    {
        using MemoryStream script = new();
        void Write(string text) => script.Write(Encoding.UTF8.GetBytes(text));
        Write("commit refs/heads/xping-history\ncommitter Seed <seed@example.com> 1767225600 +0000\ndata 5\nseed\n");
        foreach ((string path, byte[] content) in files)
        {
            Write(string.Create(CultureInfo.InvariantCulture, $"M 100644 inline {path}\ndata {content.Length}\n"));
            script.Write(content);
            Write("\n");
        }

        Write("\n");
        Git(repo, script.ToArray(), "fast-import", "--quiet");
        return Git(repo, null, "rev-parse", "refs/heads/xping-history");
    }

    private static string Git(string directory, byte[]? input, params string[] args)
    {
        GitResult result = Runner.Run(
            directory,
            args,
            new GitRunOptions
            {
                Input = input,
                Environment = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["GIT_CONFIG_GLOBAL"] = TestFolders.EmptyConfig,
                    ["GIT_CONFIG_NOSYSTEM"] = "1",
                },
            },
            CancellationToken.None);
        return result.Succeeded ? result.FirstLine : throw new InvalidOperationException($"git {string.Join(' ', args)}: {result.Error}");
    }
}
