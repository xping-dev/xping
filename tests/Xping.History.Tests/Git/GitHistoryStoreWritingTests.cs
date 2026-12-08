// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Git;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;

namespace Xping.History.Tests.Git;

public sealed class GitHistoryStoreWritingTests : IAsyncDisposable
{
    private const string RunA = "runs/a.json";
    private const string RunB = "runs/b.json";

    private readonly GitFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task TheFirstAppendCreatesAnOrphanWithMeta()
    {
        HistoryRemote remote = _f.Remote();

        Assert.Equal(AppendResult.Added, await _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(1, remote.Commits());
        Assert.Equal([HistoryPaths.Meta, RunA], remote.Files());
        HistoryRead<HistoryMeta> meta = HistoryJson.ReadMeta(Encoding.UTF8.GetBytes(remote.Text(HistoryPaths.Meta)!), HistoryPaths.Meta);
        Assert.Equal(new HistoryMeta { CreatedAt = GitFixture.Now, Producer = HistoryModels.Producer }, meta.Value);
        string unix = GitFixture.Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        Assert.Equal(
            $"xping <history@xping.invalid> {unix} xping <history@xping.invalid> {unix} |",
            remote.TextOf("log", "-1", "--format=%an <%ae> %at %cn <%ce> %ct |%P", HistoryRemote.RefName).Trim());
    }

    [Fact]
    public async Task TwoFirstAppendsBothLand()
    {
        HistoryRemote remote = _f.Remote();
        TestGit firstGit = _f.NewGit();
        GitHistoryStore first = _f.Store(remote, git: firstGit);
        GitHistoryStore second = _f.Store(remote);
        BeforeFirstPush(firstGit, () => second.AppendRunAsync(RunB, GitFixture.Bytes("b"), Ct));

        Assert.Equal(AppendResult.Added, await first.AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(2, remote.Commits());
        Assert.Equal([HistoryPaths.Meta, RunA, RunB], remote.Files());
        Assert.Equal(2, firstGit.Count("push"));
        Assert.Single(_f.Delays);
    }

    [Fact]
    public async Task ConcurrentAppendsAllLand()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        GitHistoryStore[] stores = [.. Enumerable.Range(0, 8).Select(_ => _f.Store(remote, git: _f.NewGit()))];

        AppendResult[] results = await Task.WhenAll(stores.Select((s, i) => Task.Run(() => s.AppendRunAsync($"runs/{i}.json", GitFixture.Bytes($"{i}"), Ct), Ct)));

        Assert.All(results, r => Assert.Equal(AppendResult.Added, r));
        Assert.Equal(9, remote.Commits());
        Assert.Equal(string.Empty, remote.TextOf("rev-list", "--merges", HistoryRemote.RefName));
        for (int i = 0; i < 8; i++)
            Assert.Equal($"{i}", remote.Text($"runs/{i}.json"));
    }

    [Fact]
    public async Task AnAppendAfterAnotherPushRebuildsOnTheNewTip()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/old.json", "old"));
        TestGit git = _f.NewGit();
        GitHistoryStore store = _f.Store(remote, git: git);
        BeforeFirstPush(git, () => _f.Store(remote).AppendRunAsync(RunB, GitFixture.Bytes("b"), Ct));

        Assert.Equal(AppendResult.Added, await store.AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(3, remote.Commits());
        Assert.Equal([HistoryPaths.Meta, RunA, RunB, "runs/old.json"], remote.Files());
        Assert.Equal(2, git.Count("push"));
        AssertNeverForced(git);
    }

    [Fact]
    public async Task AnAppendOfAPathAddedMeanwhileIsAlreadyExists()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        TestGit git = _f.NewGit();
        GitHistoryStore store = _f.Store(remote, git: git);
        BeforeFirstPush(git, () => _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("theirs"), Ct));

        Assert.Equal(AppendResult.AlreadyExists, await store.AppendRunAsync(RunA, GitFixture.Bytes("ours"), Ct));

        Assert.Equal("theirs", remote.Text(RunA));
        Assert.Equal(2, remote.Commits());
    }

    [Fact]
    public async Task AServerRuleRejectionIsNotRetried()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        remote.Hook("pre-receive", "echo 'GH013: Repository rule violations found' >&2\nexit 1");

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(HistoryStoreFailure.RefProtected, ex.Failure);
        Assert.Contains(HistoryRemote.RefName, ex.Message, StringComparison.Ordinal);
        Assert.Contains("GH013", ex.Message, StringComparison.Ordinal);
        Assert.Equal(1, _f.Git.Count("push"));
        Assert.Equal(1, remote.Commits());
    }

    [Theory]
    [InlineData("TF401028: The reference 'refs/heads/xping-history' has already been updated by another client, so you cannot update it. Please try again.")]
    [InlineData("failed to update ref")]
    [InlineData("cannot lock ref 'refs/heads/xping-history': is at 1a2b but expected 3c4d")]
    public async Task ARefRaceReportedByTheServerIsRetried(string reason)
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        bool first = true;
        _f.Git.Intercept = (args, run) =>
        {
            if (args[0] != "push" || !first)
                return run();

            first = false;
            string commit = args[^1].Split(':')[0];
            return Result(1, $"To {remote.Url.AbsoluteUri}\n!\t{commit}:{HistoryRemote.RefName}\t[remote rejected] ({reason})\nDone\n", "error: failed to push some refs\n");
        };

        Assert.Equal(AppendResult.Added, await _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(2, _f.Git.Count("push"));
        Assert.Equal("a", remote.Text(RunA));
    }

    [Fact]
    public async Task ATransientPushFailureIsRetried()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        int pushes = 0;
        _f.Git.Intercept = (args, run) => args[0] == "push" && ++pushes == 1
            ? Result(128, string.Empty, "fatal: unable to access 'https://example.invalid/': Failed to connect to example.invalid port 443\n")
            : run();

        Assert.Equal(AppendResult.Added, await _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(2, pushes);
        Assert.Equal(2, remote.Commits());
    }

    [Theory]
    [InlineData("remote: HTTP Basic: Access denied\nfatal: Authentication failed for 'https://gitlab.example/x.git/'")]
    [InlineData("fatal: Authentication failed for 'https://dev.azure.com/o/p/_git/r/'")]
    [InlineData("fatal: could not read Username for 'https://github.com': terminal prompts disabled")]
    [InlineData("fatal: could not read Password for 'https://x@github.com': terminal prompts disabled")]
    [InlineData("remote: Repository not found.\nfatal: repository 'https://github.com/o/r.git/' not found")]
    [InlineData("error: RPC failed; HTTP 403 curl 22 The requested URL returned error: 403")]
    [InlineData("fatal: unable to access 'https://github.com/o/r.git/': The requested URL returned error: 401")]
    public async Task AnAuthFailureIsNotRetried(string error)
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        _f.Git.Intercept = (args, run) => args[0] == "push" ? Result(128, string.Empty, error + "\n") : run();

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(HistoryStoreFailure.AuthenticationFailed, ex.Failure);
        Assert.Equal(1, _f.Git.Count("push"));
    }

    [Fact]
    public async Task ATipFetchAuthFailureIsNotRetried()
    {
        HistoryRemote remote = _f.Remote();
        _f.Git.Intercept = (args, run) => args[0] == "fetch"
            ? Result(128, string.Empty, "fatal: unable to access 'https://github.com/o/r.git/': The requested URL returned error: 403\n")
            : run();

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(HistoryStoreFailure.AuthenticationFailed, ex.Failure);
        Assert.Equal(1, _f.Git.Count("fetch"));
    }

    [Fact]
    public async Task APushThatLandedWithoutAStatusIsAdded()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        DropFirstPushStatus(_f.Git);

        IReadOnlyList<AppendResult> results = await _f.Store(remote).AppendRunsAsync([new(RunA, GitFixture.Bytes("a")), new(RunB, GitFixture.Bytes("b"))], Ct);

        Assert.Equal([AppendResult.Added, AppendResult.Added], results);
        Assert.Equal(1, _f.Git.Count("push"));
        Assert.Equal(2, remote.Commits());
    }

    [Fact]
    public async Task ACompactionThatLandedWithoutAStatusIsCommitted()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory((RunA, "a"));
        GitHistoryStore store = _f.Store(remote);
        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        DropFirstPushStatus(_f.Git);

        CompactResult result = await store.CommitCompactionAsync(snapshot, Changes((HistoryPaths.State, "s"), (RunA, null)), Ct);

        Assert.Equal(CompactResult.Committed, result);
        Assert.Equal(1, _f.Git.Count("push"));
        Assert.Equal([HistoryPaths.Meta, HistoryPaths.State], remote.Files());
    }

    [Fact]
    public async Task RetriesStopAtTheBound()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        _f.Git.Intercept = (args, run) => args[0] == "push"
            ? Result(1, $"To x\n!\t{args[^1]}\t[rejected] (fetch first)\nDone\n", "error: failed to push some refs\n")
            : run();

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(HistoryStoreFailure.PushRetriesExhausted, ex.Failure);
        Assert.Equal(10, _f.Git.Count("push"));
        Assert.Equal(1, remote.Commits());
    }

    [Fact]
    public async Task TheBackOffGrowsAndIsCapped()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        _f.Git.Intercept = (args, run) => args[0] == "push"
            ? Result(1, $"To x\n!\t{args[^1]}\t[rejected] (non-fast-forward)\nDone\n", string.Empty)
            : run();

        await Assert.ThrowsAsync<HistoryStoreException>(() => _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        // min(4 s, 250 ms × 2^(n−2)) × the fixture's fixed jitter of 0.5.
        Assert.Equal([125, 250, 500, 1000, 2000, 2000, 2000, 2000, 2000], _f.Delays.Select(d => d.TotalMilliseconds));
    }

    [Fact]
    public async Task APushTimeoutIsTimeout()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        _f.Git.Intercept = (args, run) => args[0] == "push" ? throw new GitException("git push timed out after 120 s and was stopped.") { TimedOut = true } : run();

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(HistoryStoreFailure.Timeout, ex.Failure);
        Assert.Equal(10, _f.Git.Count("push"));
    }

    [Fact]
    public async Task EveryCommitMessageCarriesSkipCi()
    {
        HistoryRemote remote = _f.Remote();
        GitHistoryStore store = _f.Store(remote);

        await store.AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct);
        await store.AppendRunsAsync([new(RunB, GitFixture.Bytes("b")), new("runs/c.json", GitFixture.Bytes("c")), new(RunA, GitFixture.Bytes("again"))], Ct);
        await store.CommitCompactionAsync((await store.OpenAsync(Ct))!, Changes((HistoryPaths.State, "s")), Ct);

        Assert.Equal(
            ["xping compact [skip ci]", "xping record: 2 run files [skip ci]", "xping record: runs/a.json [skip ci]"],
            remote.Messages());
    }

    [Fact]
    public async Task GitLabPushesCarryCiSkip()
    {
        HistoryRemote remote = _f.Remote();
        string marker = Path.Combine(_f.Folder, "push-option.txt").Replace('\\', '/');
        remote.Hook("pre-receive", $"echo \"$GIT_PUSH_OPTION_0\" > '{marker}'");

        await _f.Store(remote, pushOptions: ["ci.skip"]).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct);

        GitCall push = Assert.Single(_f.Git.Calls, c => c.Command == "push");
        Assert.Contains("ci.skip", push.Arguments);
        Assert.Equal("ci.skip", (await File.ReadAllTextAsync(marker, Ct)).Trim());
    }

    [Fact]
    public async Task AppendNeverChangesAnExistingFile()
    {
        HistoryRemote remote = _f.Remote();
        GitHistoryStore store = _f.Store(remote);
        await store.AppendRunAsync(RunA, GitFixture.Bytes("first"), Ct);
        string blob = remote.BlobId(RunA);

        Assert.Equal(AppendResult.AlreadyExists, await store.AppendRunAsync(RunA, GitFixture.Bytes("second"), Ct));

        Assert.Equal(blob, remote.BlobId(RunA));
        Assert.Equal(1, remote.Commits());
    }

    [Fact]
    public async Task CommitsAreNeverForced()
    {
        HistoryRemote remote = _f.Remote();
        GitHistoryStore store = _f.Store(remote);
        List<string> tips = [];

        await store.AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct);
        tips.Add(remote.Tip()!);
        await store.AppendRunAsync(RunB, GitFixture.Bytes("b"), Ct);
        tips.Add(remote.Tip()!);
        Assert.Equal(CompactResult.Committed, await store.CommitCompactionAsync((await store.OpenAsync(Ct))!, Changes((HistoryPaths.State, "s"), (RunA, null)), Ct));
        tips.Add(remote.Tip()!);
        GitHistoryClone clone = (await store.FetchFullAsync(Ct))!;
        Assert.True(await store.PushFromCloneAsync(clone, Git(clone.Path, "commit-tree", "-p", clone.Tip, "-m", "rollback", clone.Tip + "^{tree}"), Ct));
        tips.Add(remote.Tip()!);

        // receive.denyNonFastForwards and denyDeletes never fired: each write fast-forwarded the last.
        Assert.Equal(4, _f.Git.Count("push"));
        Assert.Equal(4, remote.Commits());
        for (int i = 1; i < tips.Count; i++)
            Assert.Equal(tips[i - 1], remote.TextOf("rev-parse", tips[i] + "^").Trim());
        AssertNeverForced(_f.Git);
    }

    [Fact]
    public async Task AnAppendKeepsNamesThatAreNotUtf8ByteForByte()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        // Two names that decode to the same string with replacement characters.
        byte[][] names = [[(byte)'x', 0xFF, (byte)'.', (byte)'j'], [(byte)'x', 0xFE, (byte)'.', (byte)'j']];
        string blob = remote.TryRun(Encoding.UTF8.GetBytes("forged"), "hash-object", "-w", "--stdin").FirstLine;
        using MemoryStream runs = new();
        foreach (byte[] name in names)
        {
            runs.Write(Encoding.ASCII.GetBytes($"100644 blob {blob}\t"));
            runs.Write(name);
            runs.WriteByte(0);
        }

        string runsTree = remote.TryRun(runs.ToArray(), "mktree", "-z").FirstLine;
        string meta = remote.Run("rev-parse", HistoryRemote.RefName + ":" + HistoryPaths.Meta);
        string root = remote.TryRun(Encoding.ASCII.GetBytes($"100644 blob {meta}\tmeta.json\0040000 tree {runsTree}\truns\0"), "mktree", "-z").FirstLine;
        string forged = Git(remote.Root, "commit-tree", "-p", remote.Tip()!, "-m", "forged", root);
        remote.Run("update-ref", HistoryRemote.RefName, forged);

        Assert.Equal(AppendResult.Added, await _f.Store(remote).AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));

        Assert.Equal(forged, remote.TextOf("rev-parse", HistoryRemote.RefName + "^").Trim());
        Assert.Equal(RunA, remote.TextOf("diff-tree", "-r", "--name-only", forged, HistoryRemote.RefName).Trim());
    }

    [Fact]
    public async Task ABranchWithoutMetaIsNeverWritten()
    {
        HistoryRemote remote = _f.Remote();
        string tip = remote.Seed(("README.md", "code"), ("src/a.cs", "class A {}"));
        GitHistoryStore store = _f.Store(remote);

        HistoryStoreException append = await Assert.ThrowsAsync<HistoryStoreException>(() => store.AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));
        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        HistoryStoreException compact = await Assert.ThrowsAsync<HistoryStoreException>(
            () => store.CommitCompactionAsync(snapshot, Changes((HistoryPaths.State, "s")), Ct));

        Assert.Equal(HistoryStoreFailure.NotHistory, append.Failure);
        Assert.Equal(HistoryStoreFailure.NotHistory, compact.Failure);
        Assert.Equal(tip, remote.Tip());
        Assert.Equal(0, _f.Git.Count("push"));
    }

    [Fact]
    public async Task ACompactionAfterARecordKeepsTheRun()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory((RunA, "a"));
        TestGit git = _f.NewGit();
        GitHistoryStore store = _f.Store(remote, git: git);
        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        BeforeFirstPush(git, () => _f.Store(remote).AppendRunAsync(RunB, GitFixture.Bytes("b"), Ct));

        CompactResult result = await store.CommitCompactionAsync(snapshot, Changes(("stats/tests/0a.json", "shard"), (RunA, null)), Ct);

        Assert.Equal(CompactResult.Committed, result);
        Assert.Equal([HistoryPaths.Meta, RunB, "stats/tests/0a.json"], remote.Files());
        Assert.Equal(2, git.Count("push"));
    }

    [Fact]
    public async Task ACompactionAfterAnotherCompactionConflicts()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory((RunA, "a"), (HistoryPaths.State, "0"));
        GitHistoryStore mine = _f.Store(remote, git: _f.NewGit());
        GitHistoryStore theirs = _f.Store(remote);
        IHistorySnapshot mySnapshot = (await mine.OpenAsync(Ct))!;
        IHistorySnapshot theirSnapshot = (await theirs.OpenAsync(Ct))!;
        Assert.Equal(CompactResult.Committed, await theirs.CommitCompactionAsync(theirSnapshot, Changes((HistoryPaths.State, "theirs")), Ct));
        string tip = remote.Tip()!;

        CompactResult result = await mine.CommitCompactionAsync(mySnapshot, Changes((HistoryPaths.State, "mine"), (RunA, null)), Ct);

        Assert.Equal(CompactResult.Conflict, result);
        Assert.Equal(tip, remote.Tip());
        Assert.Equal("theirs", remote.Text(HistoryPaths.State));
    }

    [Fact]
    public async Task ACompactionDropsFoldersThatBecomeEmpty()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory((RunA, "a"), ("stats/tests/0a.json", "shard"));
        GitHistoryStore store = _f.Store(remote);

        await store.CommitCompactionAsync((await store.OpenAsync(Ct))!, Changes(("stats/tests/0a.json", null), (RunA, null), ("runs/missing.json", null)), Ct);

        Assert.Equal([HistoryPaths.Meta], remote.Files());
        Assert.Equal(string.Empty, remote.TextOf("ls-tree", "-d", HistoryRemote.RefName).Trim());
    }

    [Fact]
    public async Task NoHookFromGlobalConfigRuns()
    {
        HistoryRemote remote = _f.Remote();
        string hooks = Path.Combine(_f.Folder, "global-hooks");
        string marker = Path.Combine(_f.Folder, "hook-ran.txt").Replace('\\', '/');
        Directory.CreateDirectory(hooks);
        foreach (string name in new[] { "reference-transaction", "pre-push", "post-commit", "pre-auto-gc" })
        {
            string path = Path.Combine(hooks, name);
            await File.WriteAllTextAsync(path, $"#!/bin/sh\necho {name} >> '{marker}'\n", Ct);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        _f.Git.SetGlobal("core.hooksPath", hooks);

        // Over file:// the server's receive-pack inherits the client's global config; server-side
        // hooks aren't the store's to stop.
        remote.Config("core.hooksPath", Path.Combine(remote.Root, "hooks"));
        GitHistoryStore store = _f.Store(remote);

        await store.AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct);
        await (await store.OpenAsync(Ct))!.ReadAsync(RunA, Ct);

        Assert.False(File.Exists(marker), File.Exists(marker) ? await File.ReadAllTextAsync(marker, Ct) : null);
        Assert.Equal("a", remote.Text(RunA));
    }

    [Fact]
    public async Task AReadOnlyStoreRefusesWrites()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory();
        GitHistoryStore store = _f.Store(remote, writable: false);

        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendRunAsync(RunA, GitFixture.Bytes("a"), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.CommitCompactionAsync(snapshot, Changes((HistoryPaths.State, "s")), Ct));
    }

    [Fact]
    public async Task ARollbackIsPushedFromTheClone()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory((RunA, "a"));
        remote.Seed((HistoryPaths.Meta, null));
        GitHistoryStore store = _f.Store(remote);
        GitHistoryClone clone = (await store.FetchFullAsync(Ct))!;
        string restored = Git(clone.Path, "commit-tree", "-p", clone.Tip, "-m", "rollback", clone.Tip + "~1^{tree}");
        string broken = Git(clone.Path, "commit-tree", "-p", clone.Tip, "-m", "no meta", clone.Tip + "^{tree}");

        HistoryStoreException notHistory = await Assert.ThrowsAsync<HistoryStoreException>(() => store.PushFromCloneAsync(clone, broken, Ct));
        Assert.True(await store.PushFromCloneAsync(clone, restored, Ct));

        Assert.Equal(HistoryStoreFailure.NotHistory, notHistory.Failure);
        Assert.Equal(restored, remote.Tip());
        Assert.False(await store.PushFromCloneAsync(clone, Git(clone.Path, "commit-tree", "-p", clone.Tip, "-m", "stale", clone.Tip + "~1^{tree}"), Ct));
    }

    private static void BeforeFirstPush(TestGit git, Func<Task> action)
    {
        bool done = false;
        git.Intercept = (args, run) =>
        {
            if (args[0] == "push" && !done)
            {
                done = true;
                Task.Run(action).GetAwaiter().GetResult();
            }

            return run();
        };
    }

    private static void DropFirstPushStatus(TestGit git)
    {
        bool done = false;
        git.Intercept = (args, run) =>
        {
            GitResult result = run();
            if (args[0] != "push" || done)
                return result;

            done = true;
            return Result(128, string.Empty, "fatal: the remote end hung up unexpectedly\n");
        };
    }

    private static void AssertNeverForced(TestGit git)
    {
        foreach (GitCall push in git.Calls.Where(c => c.Command == "push"))
        {
            Assert.DoesNotContain(push.Arguments, a => a.StartsWith("--force", StringComparison.Ordinal) || a is "-f" or "--delete" or "-d" or "--mirror");
            Assert.DoesNotContain(push.Arguments, a => a.StartsWith('+') || a.StartsWith(':'));
        }
    }

    private static GitResult Result(int exitCode, string output, string error) => new(exitCode, Encoding.UTF8.GetBytes(output), error);

    private static string Git(string repo, params string[] args)
    {
        GitRunOptions options = new()
        {
            Environment = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_CONFIG_GLOBAL"] = TestFolders.EmptyConfig,
                ["GIT_CONFIG_NOSYSTEM"] = "1",
                ["GIT_AUTHOR_NAME"] = "Repair",
                ["GIT_AUTHOR_EMAIL"] = "repair@example.com",
                ["GIT_COMMITTER_NAME"] = "Repair",
                ["GIT_COMMITTER_EMAIL"] = "repair@example.com",
            },
        };
        GitResult result = new GitRunner().Run(repo, args, options, CancellationToken.None);
        return result.Succeeded ? result.FirstLine : throw new InvalidOperationException(result.Error);
    }

    private static Dictionary<string, ReadOnlyMemory<byte>?> Changes(params (string Path, string? Content)[] changes) =>
        changes.ToDictionary(c => c.Path, c => c.Content is null ? null : (ReadOnlyMemory<byte>?)GitFixture.Bytes(c.Content), StringComparer.Ordinal);
}
