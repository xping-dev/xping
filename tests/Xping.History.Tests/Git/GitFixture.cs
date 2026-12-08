// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Concurrent;
using System.Text;
using Xping.Core.Git;
using Xping.History.Git;
using Xping.History.Git.Internals;

namespace Xping.History.Tests.Git;

/// <summary>
/// Runs the store's git calls for real, with the developer's config shut out (a per-fixture global
/// config file tests can write to), and records every call. A test can replace a call's result.
/// </summary>
internal sealed class TestGit : IGitProcess
{
    private static readonly GitRunnerProcess Real = new(new GitRunner());

    private int _running;
    private int _maxRunning;

    public TestGit(string globalConfig) => GlobalConfig = globalConfig;

    public string GlobalConfig { get; }

    public ConcurrentQueue<GitCall> Calls { get; } = new();

    /// <summary>Replaces a call: gets the arguments and the real call, returns the result to use.</summary>
    public Func<IReadOnlyList<string>, Func<GitResult>, GitResult>? Intercept { get; set; }

    public int MaxConcurrent => Volatile.Read(ref _maxRunning);

    public GitResult Run(string directory, IReadOnlyList<string> arguments, GitRunOptions options, CancellationToken cancellationToken)
    {
        Dictionary<string, string> environment = new(options.Environment, StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = GlobalConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        };
        GitRunOptions isolated = options with { Environment = environment };
        Calls.Enqueue(new GitCall([.. arguments], isolated));

        int running = Interlocked.Increment(ref _running);
        int max;
        while (running > (max = Volatile.Read(ref _maxRunning)) && Interlocked.CompareExchange(ref _maxRunning, running, max) != max)
        {
        }

        try
        {
            GitResult Call() => Real.Run(directory, arguments, isolated, cancellationToken);
            return Intercept is { } intercept ? intercept(arguments, Call) : Call();
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }

    public int Count(string command, string? flag = null) =>
        Calls.Count(c => c.Command == command && (flag is null || c.Arguments.Contains(flag)));

    public void SetGlobal(string key, string value)
    {
        GitResult result = new GitRunner().Run(Path.GetDirectoryName(GlobalConfig)!, ["config", "--file", GlobalConfig, "--add", key, value], CancellationToken.None);
        if (!result.Succeeded)
            throw new InvalidOperationException(result.Error);
    }
}

internal sealed record GitCall(IReadOnlyList<string> Arguments, GitRunOptions Options)
{
    public string Command => Arguments.FirstOrDefault(a => !a.StartsWith('-') && !a.Contains('=', StringComparison.Ordinal)) ?? string.Empty;
}

/// <summary>Creates remotes and stores for one test and deletes them afterwards.</summary>
internal sealed class GitFixture : IAsyncDisposable
{
    private readonly List<IDisposable> _owned = [];
    private readonly List<GitHistoryStore> _stores = [];

    public GitFixture()
    {
        Folder = TestFolders.Create("xping-fixture-");
        string config = Path.Combine(Folder, "global.gitconfig");
        File.WriteAllText(config, string.Empty);
        Git = new TestGit(config);
    }

    public string Folder { get; }

    public TestGit Git { get; }

    public ConcurrentQueue<TimeSpan> Delays { get; } = new();

    public static DateTimeOffset Now { get; } = new(2026, 12, 1, 8, 30, 0, TimeSpan.Zero);

    public HistoryRemote Remote(bool allowFilter = true, bool allowAnyId = true)
    {
        HistoryRemote remote = HistoryRemote.Create(allowFilter, allowAnyId);
        _owned.Add(remote);
        return remote;
    }

    public GitHistoryStore Store(
        HistoryRemote remote,
        bool writable = true,
        GitHistoryLimits? limits = null,
        TestGit? git = null,
        Uri? url = null,
        GitCredential? read = null,
        GitCredential? write = null,
        IReadOnlyList<string>? pushOptions = null)
    {
        ArgumentNullException.ThrowIfNull(remote);
        GitHistoryStoreOptions options = new(
            new GitHistoryRemote(url ?? remote.Url, read, write, pushOptions ?? []),
            HistoryRemote.Ref,
            writable,
            HistoryModels.Producer,
            new FixedTime(Now),
            (delay, _) =>
            {
                Delays.Enqueue(delay);
                return Task.CompletedTask;
            },
            () => 0.5);
        GitHistoryStore store = GitHistoryStore.Remote(git ?? Git, options, limits ?? GitHistoryLimits.Default);
        _stores.Add(store);
        return store;
    }

    public GitHistoryStore Local(string repoRoot)
    {
        GitHistoryStore store = GitHistoryStore.LocalRef(Git, repoRoot, HistoryRemote.Ref, GitHistoryLimits.Default);
        _stores.Add(store);
        return store;
    }

    public TestGit NewGit()
    {
        string config = Path.Combine(Folder, Guid.NewGuid().ToString("N")[..8] + ".gitconfig");
        File.WriteAllText(config, string.Empty);
        return new TestGit(config);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (GitHistoryStore store in _stores)
            await store.DisposeAsync();
        foreach (IDisposable owned in _owned)
            owned.Dispose();
        TestFolders.Delete(Folder);
    }

    public static ReadOnlyMemory<byte> Bytes(string text) => Encoding.UTF8.GetBytes(text);

    public static string Text(ReadOnlyMemory<byte> bytes) => Encoding.UTF8.GetString(bytes.Span);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
