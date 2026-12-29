// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.History.Git;
using Xping.History.Git.Internals;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Testing;

namespace Xping.History.Tests.Git;

public sealed class GitHistoryStoreReadingTests : IAsyncDisposable
{
    private readonly GitFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public async Task AMissingRefIsNoHistory()
    {
        HistoryRemote remote = _f.Remote();

        Assert.Null(await _f.Store(remote, writable: false).OpenAsync(Ct));
    }

    [Fact]
    public async Task OpeningDownloadsNoBlobs()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"), ("stats/state.json", "s"));
        GitHistoryStore store = _f.Store(remote, writable: false);

        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;

        Assert.Equal([HistoryPaths.Meta, "runs/a.json", "stats/state.json"], snapshot.List(""));
        Assert.Equal(0, LocalBlobs(store.RepositoryPath!));
    }

    [Fact]
    public async Task ReadManyFetchesMissingBlobsInOneRequest()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"), ("runs/b.json", "b"), ("stats/state.json", "s"));
        IHistorySnapshot snapshot = (await _f.Store(remote, writable: false).OpenAsync(Ct))!;

        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> read = await snapshot.ReadManyAsync(["runs/a.json", "runs/b.json", "stats/state.json", "runs/missing.json"], Ct);

        Assert.Equal(["a", "b", "s"], read.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => GitFixture.Text(p.Value)));
        Assert.Equal(1, _f.Git.Count("fetch", "--stdin"));
    }

    [Fact]
    public async Task AGitThatDiesOnAPromisedBlobStillReads()
    {
        // Ubuntu's git 2.43.0 (the .NET SDK image) has GIT_NO_LAZY_FETCH and dies on a promised blob
        // where newer git answers "missing" (Spec 049 §16). cat-file must only see blobs that are here.
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"), ("stats/state.json", "s"));
        _f.Git.Intercept = DieOnPromisedBlobs;
        IHistorySnapshot snapshot = (await _f.Store(remote, writable: false).OpenAsync(Ct))!;

        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> read = await snapshot.ReadManyAsync(["runs/a.json", "stats/state.json"], Ct);

        Assert.Equal(["a", "s"], read.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => GitFixture.Text(p.Value)));
        Assert.Equal(1, _f.Git.Count("fetch", "--stdin"));
    }

    [Fact]
    public async Task ASecondReadOfTheSameBlobDoesNotFetch()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        GitHistoryStore store = _f.Store(remote, writable: false);
        await (await store.OpenAsync(Ct))!.ReadAsync("runs/a.json", Ct);

        IHistorySnapshot later = (await store.OpenAsync(Ct))!;
        ReadOnlyMemory<byte>? again = await later.ReadAsync("runs/a.json", Ct);

        Assert.Equal("a", GitFixture.Text(again!.Value));
        Assert.Equal(1, _f.Git.Count("fetch", "--stdin"));
    }

    [Fact]
    public async Task AServerWithoutFilterSupportStillReadsWithXPD044()
    {
        HistoryRemote remote = _f.Remote(allowFilter: false);
        remote.SeedHistory(("runs/a.json", "a"));
        GitHistoryStore store = _f.Store(remote, writable: false);

        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        ReadOnlyMemory<byte>? read = await snapshot.ReadAsync("runs/a.json", Ct);
        await (await store.OpenAsync(Ct))!.ReadAsync(HistoryPaths.Meta, Ct);

        Assert.Equal("a", GitFixture.Text(read!.Value));
        Assert.Equal(0, _f.Git.Count("fetch", "--stdin"));
        Diagnostic note = Assert.Single(store.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryPartialCloneUnsupported, note.Code);
        Assert.Equal(DiagnosticSeverity.Info, note.Severity);
    }

    [Fact]
    public async Task AServerRefusingBlobsByIdFallsBackWithXPD044()
    {
        HistoryRemote remote = _f.Remote(allowAnyId: false);
        remote.SeedHistory(("runs/a.json", "a"), ("runs/b.json", "b"));

        // Protocol v2 serves any object it has; v0 enforces allowAnySHA1InWant.
        _f.Git.SetGlobal("protocol.version", "0");
        GitHistoryStore store = _f.Store(remote, writable: false);

        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> read = await snapshot.ReadManyAsync(["runs/a.json", "runs/b.json"], Ct);
        IHistorySnapshot again = (await store.OpenAsync(Ct))!;

        Assert.Equal("a", GitFixture.Text(read["runs/a.json"]));
        Assert.Equal("b", GitFixture.Text(read["runs/b.json"]));
        Assert.NotNull(await again.ReadAsync(HistoryPaths.Meta, Ct));
        Assert.Equal(DiagnosticCodes.HistoryPartialCloneUnsupported, Assert.Single(store.Diagnostics).Code);
        Assert.Equal(1, _f.Git.Count("fetch", "--stdin"));
    }

    [Fact]
    public async Task ASnapshotStaysPinnedWhenTheServerRefusesBlobsByIdAndTheRefMoved()
    {
        HistoryRemote remote = _f.Remote(allowAnyId: false);
        remote.SeedHistory(("runs/a.json", "a"), (HistoryPaths.State, "old"));
        _f.Git.SetGlobal("protocol.version", "0");
        GitHistoryStore store = _f.Store(remote, writable: false);
        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;
        remote.Seed((HistoryPaths.State, "new"));

        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> read = await snapshot.ReadManyAsync(["runs/a.json", HistoryPaths.State], Ct);
        ReadOnlyMemory<byte>? later = await (await store.OpenAsync(Ct))!.ReadAsync(HistoryPaths.State, Ct);

        Assert.Equal("old", GitFixture.Text(read[HistoryPaths.State]));
        Assert.Equal("a", GitFixture.Text(read["runs/a.json"]));
        Assert.Equal("new", GitFixture.Text(later!.Value));
        Assert.Equal(DiagnosticCodes.HistoryPartialCloneUnsupported, Assert.Single(store.Diagnostics).Code);
    }

    [Fact]
    public async Task AnOlderSnapshotReadsAfterANewerOneMadeTheWholeTipRepo()
    {
        HistoryRemote remote = _f.Remote(allowAnyId: false);
        remote.SeedHistory(("runs/a.json", "a"), (HistoryPaths.State, "old"));
        _f.Git.SetGlobal("protocol.version", "0");
        _f.Git.Intercept = DieOnAMissingCommit;
        GitHistoryStore store = _f.Store(remote, writable: false);
        IHistorySnapshot older = (await store.OpenAsync(Ct))!;
        remote.Seed((HistoryPaths.State, "new"));
        IHistorySnapshot newer = (await store.OpenAsync(Ct))!;

        ReadOnlyMemory<byte>? later = await newer.ReadAsync(HistoryPaths.State, Ct);
        ReadOnlyMemory<byte>? earlier = await older.ReadAsync(HistoryPaths.State, Ct);

        Assert.Equal("new", GitFixture.Text(later!.Value));
        Assert.Equal("old", GitFixture.Text(earlier!.Value));
        Assert.Equal(DiagnosticCodes.HistoryPartialCloneUnsupported, Assert.Single(store.Diagnostics).Code);
    }

    [Fact]
    public async Task AReadOverTheTotalLimitIsXPD042()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "aaaaaaaa"), ("runs/b.json", "bbbbbbbb"));
        IHistorySnapshot snapshot = (await _f.Store(remote, writable: false, limits: new GitHistoryLimits { MaxReadBytes = 12 }).OpenAsync(Ct))!;

        Assert.Equal("aaaaaaaa", GitFixture.Text((await snapshot.ReadAsync("runs/a.json", Ct))!.Value));
        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => snapshot.ReadManyAsync(["runs/a.json", "runs/b.json"], Ct));

        Assert.Equal(HistoryStoreFailure.Unreadable, ex.Failure);
        Assert.Equal(DiagnosticCodes.HistoryUnavailable, ex.ToDiagnostic().Code);
        Assert.Equal(DiagnosticSeverity.Warning, ex.ToDiagnostic().Severity);
    }

    [Fact]
    public async Task AnLsTreeOverTheOutputLimitIsXPD042()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory([.. Enumerable.Range(0, 10).Select(i => ($"runs/{i}.json", (string?)"x"))]);
        GitHistoryStore store = _f.Store(remote, writable: false, limits: new GitHistoryLimits { MaxTreeOutputBytes = 200 });

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => store.OpenAsync(Ct));

        Assert.Equal(HistoryStoreFailure.Unreadable, ex.Failure);
        Assert.Contains("200 bytes", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATreeOverTheEntryLimitIsUnavailable()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"), ("runs/b.json", "b"));
        GitHistoryStore store = _f.Store(remote, writable: false, limits: new GitHistoryLimits { MaxTreeEntries = 2 });

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => store.OpenAsync(Ct));

        Assert.Equal(HistoryStoreFailure.Unreadable, ex.Failure);
        Assert.Equal(DiagnosticCodes.HistoryUnavailable, ex.ToDiagnostic().Code);
    }

    [Fact]
    public async Task ABlobOverTheLimitIsNeverReadAndIsInvalid()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        IHistorySnapshot snapshot = (await _f.Store(remote, writable: false, limits: new GitHistoryLimits { MaxBlobBytes = 16 }).OpenAsync(Ct))!;

        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> read = await snapshot.ReadManyAsync([HistoryPaths.Meta, "runs/a.json"], Ct);

        Assert.True(read[HistoryPaths.Meta].IsEmpty);
        Assert.False(HistoryJson.ReadMeta(read[HistoryPaths.Meta], HistoryPaths.Meta).IsValid);
        Assert.Equal("a", GitFixture.Text(read["runs/a.json"]));
        Assert.All(_f.Git.Calls.Where(c => c.Arguments.Contains("--batch")), c => Assert.DoesNotContain(remote.BlobId(HistoryPaths.Meta), Encoding.UTF8.GetString(c.Options.Input!), StringComparison.Ordinal));
    }

    [Fact]
    public async Task NonRegularEntriesAreNotListed()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        remote.SeedEntries(
        [
            ("runs/exec.json", Encoding.UTF8.GetBytes("x"), "100755"),
            ("runs/link.json", Encoding.UTF8.GetBytes("a.json"), "120000"),
            ("runs/module", Encoding.UTF8.GetBytes(HistoryModels.Sha), "160000"),
        ]);

        IHistorySnapshot snapshot = (await _f.Store(remote, writable: false).OpenAsync(Ct))!;

        Assert.Equal(["runs/a.json", "runs/exec.json"], snapshot.List(HistoryPaths.Runs));
        Assert.Null(await snapshot.ReadAsync("runs/link.json", Ct));
    }

    [Theory]
    [InlineData("insteadOf")]
    [InlineData("pushInsteadOf")]
    public async Task AnInsteadOfRewriteIsRefused(string rule)
    {
        HistoryRemote remote = _f.Remote();
        HistoryRemote elsewhere = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        _f.Git.SetGlobal($"url.{elsewhere.Url.AbsoluteUri}.{rule}", remote.Url.AbsoluteUri);

        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => _f.Store(remote).OpenAsync(Ct));

        Assert.Equal(HistoryStoreFailure.Unreachable, ex.Failure);
        Assert.Contains(elsewhere.Url.AbsoluteUri, ex.Message, StringComparison.Ordinal);
        Assert.Equal(0, _f.Git.Count("fetch"));
    }

    [Fact]
    public async Task OneInstanceRunsOneOperationAtATime()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        GitHistoryStore store = _f.Store(remote);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(
            async () =>
            {
                if (i % 2 == 0)
                    await store.AppendRunAsync($"runs/{i}.json", GitFixture.Bytes("x"), Ct);
                else
                    await (await store.OpenAsync(Ct))!.ReadAsync("runs/a.json", Ct);
            },
            Ct)));

        Assert.Equal(1, _f.Git.MaxConcurrent);
    }

    [Fact]
    public async Task TheCheckoutIsNeverTouched()
    {
        HistoryRemote remote = _f.Remote();
        using TempGitRepo checkout = TempGitRepo.Init();
        checkout.Commit("code", ("src/a.cs", "class A {}"));
        checkout.Run("remote", "add", "origin", remote.Url.AbsoluteUri);
        string[] before = Describe(checkout);

        GitHistoryStore store = _f.Store(remote);
        await store.AppendRunAsync("runs/a.json", GitFixture.Bytes("a"), Ct);
        await (await store.OpenAsync(Ct))!.ReadAsync("runs/a.json", Ct);

        Assert.Equal(before, Describe(checkout));
        Assert.DoesNotContain(_f.Git.Calls, c => c.Arguments.Contains(checkout.Root));
    }

    [Fact]
    public async Task HistoryIsReadFromTheNamedRemoteNotOrigin()
    {
        HistoryRemote target = _f.Remote();
        HistoryRemote fork = _f.Remote();
        target.SeedHistory(("runs/target.json", "target"));
        fork.SeedHistory(("runs/poisoned.json", "poisoned"));
        using TempGitRepo checkout = TempGitRepo.Init();
        checkout.Run("remote", "add", "origin", fork.Url.AbsoluteUri);

        IHistorySnapshot snapshot = (await _f.Store(target, writable: false).OpenAsync(Ct))!;

        Assert.Equal(["runs/target.json"], snapshot.List(HistoryPaths.Runs));
    }

    [Fact]
    public async Task ALocalReadNeverFetches()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        using TempGitRepo clone = Clone(remote, blobless: false);
        clone.Run("remote", "set-url", "origin", new Uri(Path.Combine(_f.Folder, "gone.git")).AbsoluteUri);
        GitHistoryStore store = _f.Local(clone.Root);

        IHistorySnapshot snapshot = (await store.OpenAsync(Ct))!;

        Assert.Equal("a", GitFixture.Text((await snapshot.ReadAsync("runs/a.json", Ct))!.Value));
        Assert.Equal(0, _f.Git.Count("fetch"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendRunAsync("runs/b.json", GitFixture.Bytes("b"), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.FetchFullAsync(Ct));
    }

    [Fact]
    public async Task ALocalReadWithoutTheRemoteTrackingRefIsNoHistory()
    {
        using TempGitRepo clone = TempGitRepo.Init();
        clone.Commit("code", ("a.txt", "a"));

        Assert.Null(await _f.Local(clone.Root).OpenAsync(Ct));
    }

    [Fact]
    public async Task AMissingLocalBlobIsXPD042()
    {
        // Older git fetches a missing blob lazily whatever GIT_NO_LAZY_FETCH says (Spec 026 §5.5).
        Assert.SkipUnless(GitVersion.AtLeast(2, 44), "GIT_NO_LAZY_FETCH needs git 2.44.");
        // Content of its own: the clone's checkout has a blob "a" (Clone's a.txt).
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "only on the history branch"));
        using TempGitRepo clone = Clone(remote, blobless: true);

        IHistorySnapshot snapshot = (await _f.Local(clone.Root).OpenAsync(Ct))!;
        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => snapshot.ReadAsync("runs/a.json", Ct));

        Assert.Equal(DiagnosticCodes.HistoryUnavailable, ex.ToDiagnostic().Code);
        string hint = $"git fetch --refetch --no-filter origin {HistoryRemote.Ref}";
        Assert.Contains(hint, ex.Message, StringComparison.Ordinal);

        clone.Run(hint.Split(' ')[1..]);
        IHistorySnapshot fixedSnapshot = (await _f.Local(clone.Root).OpenAsync(Ct))!;
        Assert.Equal("only on the history branch", GitFixture.Text((await fixedSnapshot.ReadAsync("runs/a.json", Ct))!.Value));
    }

    [Fact]
    public async Task AMissingLocalBlobIsXPD042OnAGitThatDiesOnIt()
    {
        Assert.SkipUnless(GitVersion.AtLeast(2, 44), "GIT_NO_LAZY_FETCH needs git 2.44.");
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "only on the history branch"));
        using TempGitRepo clone = Clone(remote, blobless: true);
        _f.Git.Intercept = DieOnPromisedBlobs;

        IHistorySnapshot snapshot = (await _f.Local(clone.Root).OpenAsync(Ct))!;
        HistoryStoreException ex = await Assert.ThrowsAsync<HistoryStoreException>(() => snapshot.ReadAsync("runs/a.json", Ct));

        Assert.Contains($"git fetch --refetch --no-filter origin {HistoryRemote.Ref}", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFullFetchHasEveryCommitAndBlob()
    {
        HistoryRemote remote = _f.Remote();
        remote.SeedHistory(("runs/a.json", "a"));
        remote.Seed(("runs/b.json", "b"));
        remote.Seed(("runs/a.json", null), ("stats/state.json", "s"));
        GitHistoryStore store = _f.Store(remote, writable: false);
        await store.OpenAsync(Ct);

        GitHistoryClone clone = (await store.FetchFullAsync(Ct))!;

        Assert.Equal(remote.Tip(), clone.Tip);
        Assert.Equal("3", Git(clone.Path, "rev-list", "--count", clone.Tip).Trim());
        Assert.Equal("false", Git(clone.Path, "rev-parse", "--is-shallow-repository").Trim());
        Assert.DoesNotContain('?', Git(clone.Path, "rev-list", "--objects", "--missing=print", clone.Tip));
        Assert.Equal("a", Git(clone.Path, "cat-file", "blob", clone.Tip + "~2:runs/a.json"));

        string next = remote.Seed(("runs/c.json", "c"));
        Assert.Equal(next, (await store.RefreshFullAsync(clone, Ct))!.Tip);
    }

    [Fact]
    public async Task AFullFetchOfAMissingRefIsNull()
    {
        Assert.Null(await _f.Store(_f.Remote(), writable: false).FetchFullAsync(Ct));
    }

    private static int LocalBlobs(string repo) =>
        Git(repo, "cat-file", "--batch-all-objects", "--batch-check").Split('\n').Count(l => l.Contains(" blob ", StringComparison.Ordinal));

    private static string Git(string repo, params string[] args)
    {
        GitResult result = new GitRunner().Run(repo, args, new GitRunOptions { NoLazyFetch = true }, CancellationToken.None);
        return result.Succeeded ? result.OutputText : throw new InvalidOperationException(result.Error);
    }

    private static string[] Describe(TempGitRepo repo) =>
    [
        repo.TryRun(null, "status", "--porcelain").OutputText,
        repo.TryRun(null, "for-each-ref").OutputText,
        repo.TryRun(null, "config", "--list", "--local").OutputText,
    ];

    // cat-file as Ubuntu's git 2.43.0 runs it with lazy fetching off: asked for a blob the repo lacks,
    // it dies with exit 128 instead of printing "<id> missing".
    private static GitResult DieOnPromisedBlobs(IReadOnlyList<string> arguments, Func<GitResult> run)
    {
        GitResult result = run();
        if (arguments[0] != "cat-file" || !result.Succeeded)
            return result;

        string? missing = result.OutputText.Split('\n').FirstOrDefault(line => line.EndsWith(" missing", StringComparison.Ordinal));
        return missing is null
            ? result
            : new GitResult(
                128,
                ReadOnlyMemory<byte>.Empty,
                $"warning: lazy fetching disabled; some objects may not be available\nfatal: could not fetch {missing.Split(' ')[0]} from promisor remote\n");
    }

    // rev-list as Ubuntu's git 2.43.0 runs it: started from a commit the repo lacks, it dies with
    // "bad object" where newer git prints "?<commit>" with --missing=print.
    private static GitResult DieOnAMissingCommit(IReadOnlyList<string> arguments, Func<GitResult> run)
    {
        GitResult result = run();
        if (arguments[0] != "rev-list" || !result.Succeeded)
            return result;

        string commit = arguments[^1];
        return result.OutputText.Split('\n').Contains("?" + commit, StringComparer.Ordinal)
            ? new GitResult(128, ReadOnlyMemory<byte>.Empty, $"fatal: bad object {commit}\n")
            : result;
    }

    private static TempGitRepo Clone(HistoryRemote remote, bool blobless)
    {
        TempGitRepo clone = TempGitRepo.Init();
        clone.Commit("code", ("a.txt", "a"));
        clone.Run("remote", "add", "origin", remote.Url.AbsoluteUri);
        if (blobless)
        {
            clone.Run("config", "core.repositoryformatversion", "1");
            clone.Run("config", "remote.origin.promisor", "true");
            clone.Run("config", "remote.origin.partialclonefilter", "blob:none");
            clone.Run("config", "extensions.partialClone", "origin");
            clone.Run("fetch", "-q", "--filter=blob:none", "origin");
        }
        else
        {
            clone.Run("fetch", "-q", "origin");
        }

        return clone;
    }
}

internal static class GitVersion
{
    private static readonly Lazy<Version> Installed = new(() =>
    {
        string text = new GitRunner().Run(Path.GetTempPath(), ["version"], CancellationToken.None).FirstLine;
        string number = text.Replace("git version ", string.Empty, StringComparison.Ordinal).Split(' ')[0];
        string[] parts = number.Split('.');
        return new Version(int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
    });

    public static bool AtLeast(int major, int minor) => Installed.Value >= new Version(major, minor);
}
