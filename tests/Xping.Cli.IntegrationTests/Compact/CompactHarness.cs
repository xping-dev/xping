// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.Check;
using Xping.Cli.Compact;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.IntegrationTests.Check;
using Xping.Cli.Pipeline;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Fold;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.History.Verification;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Session.Models.Environments;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Compact;

/// <summary>
/// Runs <c>compact</c> in process (Spec 041 §11.2): a fake provider, a real repository, a history
/// branch in a local bare repository and a fixed clock.
/// </summary>
internal static class CompactHarness
{
    public const string WriterToken = "xping_writer_compactHarness";
    public const string JobToken = "ghs_jobToken_compactHarness";
    public const string Linux = "linux-x64/test";
    public const string Windows = "windows-x64/test";
    public const string AddsItem = "fqn:Shop.Tests.CartTests.AddsItem";
    public const string RemovesItem = "fqn:Shop.Tests.CartTests.RemovesItem";
    public const string Checkout = "fqn:Shop.Tests.CheckoutTests.PaysByCard";

    /// <summary>The fixture's first run.</summary>
    public static readonly DateTimeOffset Day0 = new(2026, 6, 1, 3, 0, 0, TimeSpan.Zero);

    /// <summary>When the fixture's compaction runs: 120 days after <see cref="Day0"/>.</summary>
    public static readonly DateTimeOffset Now = Day0.AddDays(120);

    public static readonly HistoryProducer Producer = new(ProducerInfo.XpingName, "0.0.0");

    private static readonly GitRunner Git = new();

    public static ProviderSecrets Secrets { get; } =
        new(new VcsCredential(JobToken), new VcsCredential(WriterToken), new VcsCredential(JobToken), []);

    /// <summary>A scheduled GitHub run on <c>main</c>, the default branch, with the writer credential.</summary>
    public static ProviderContext Scheduled(string sha) => new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = RunEvent.Scheduled,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Repository = "acme/shop",
        RunId = "9001",
        RunAttempt = 1,
        JobAttempt = "1",
        CommitSha = sha,
        Branch = "main",
        DefaultBranch = "main",
        Job = new JobIdentity { Name = "compact" },
        Tokens = new TokenPresence(Api: true, HistoryWriter: true),
    };

    public static CompactOptions Options(bool dryRun = false, int? retainDays = null, ProviderChoice provider = ProviderChoice.Auto) =>
        new(HistoryRef: null, retainDays, provider, dryRun);

    /// <summary>Runs <c>compact</c> once at <paramref name="now"/>.</summary>
    public static async Task<CompactRun> RunAsync(
        string root,
        ProviderContext? context,
        CompactOptions options,
        IHistoryStoreFactory history,
        IHistoryVerifier? verifier = null,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        var adapter = new FakeProviderAdapter(context?.Provider ?? SessionCiProvider.GitHub)
        {
            Active = context is not null,
            Context = context ?? new ProviderContext { Provider = SessionCiProvider.GitHub, Event = RunEvent.Scheduled },
            Secrets = Secrets,
            Api = NoProviderApi.Instance,
        };
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var providers = new ProviderContextSource(new FakeEnvironment(), [adapter], NullLogger<ProviderContextSource>.Instance);
        var time = new FakeTimeProvider(now ?? Now);
        var cli = new CliContext(output, error, new StubWorkspace(root), new FakeReporter(), time, providers) { History = history };

        GitRunner git = new();
        CompactPipeline pipeline = new(
            cli, new ProviderStage(cli), git, new Xping.Core.Changes.GitChangeSource(git), history, verifier ?? new FakeVerifier(), time);
        int exitCode = await pipeline.RunAsync(options, cancellationToken);
        return new CompactRun(exitCode, output.ToString(), error.ToString(), pipeline.Diagnostics);
    }

    /// <summary>One run in <paramref name="environment"/>, started at <paramref name="startedAt"/>.</summary>
    public static RunFile Run(int id, string environment, DateTimeOffset startedAt, params RunTest[] tests) => new()
    {
        Producer = Producer,
        Run = new RunInfo
        {
            Provider = SessionCiProvider.GitHub,
            Repository = "acme/shop",
            RunId = id.ToString("D5", CultureInfo.InvariantCulture),
            JobAttempt = "1",
            CommitSha = new string((char)('a' + (id % 6)), 40),
            Branch = "main",
            StartedAt = startedAt,
            RecordedAt = startedAt.AddMinutes(5),
        },
        Environment = new SessionEnvironment { Key = environment, KeySource = EnvironmentKeySource.Override },
        Tests = tests.Length > 0 ? tests : [HistoryBranch.Pass(AddsItem, 10)],
    };

    /// <summary>The fixture's tests for run <paramref name="n"/>: a steady pass, a flaky test, a sometimes failing one.</summary>
    public static RunTest[] FixtureTests(int n) =>
    [
        HistoryBranch.Pass(AddsItem, 10 + (n % 4)),
        n % 5 == 0 ? HistoryBranch.Flaky(RemovesItem, 20) : HistoryBranch.Pass(RemovesItem, 18),
        n % 7 == 0 ? HistoryBranch.Fail(Checkout) : HistoryBranch.Pass(Checkout, 300 + n),
    ];

    /// <summary>Compacts the branch as an earlier <c>compact</c> did, at <paramref name="now"/>.</summary>
    public static async Task FoldAsync(HistoryBranch history, DateTimeOffset now, int retainDays, CancellationToken cancellationToken)
    {
        await using GitHistoryStore store = history.Store(writable: true);
        IHistorySnapshot snapshot = (await store.OpenAsync(cancellationToken))!;
        CompactionPlan plan = await HistoryCompaction.PlanAsync(
            snapshot, new HistoryOptions { Producer = Producer, Window = 100, RetainDays = retainDays }, now, cancellationToken);
        Assert.False(plan.Refused);
        Assert.Equal(CompactResult.Committed, await store.CommitCompactionAsync(snapshot, plan.Changes(), cancellationToken));
    }

    /// <summary>One file on the tip, as bytes; null when it isn't there.</summary>
    public static byte[]? Blob(HistoryBranch history, string path)
    {
        GitResult result = Git.Run(history.Root, ["cat-file", "blob", $"refs/heads/{CheckHarness.HistoryRef}:{path}"], CancellationToken.None);
        return result.Succeeded ? result.Output.ToArray() : null;
    }

    /// <summary>The tip's commit; null when there is no branch.</summary>
    public static string? Tip(HistoryBranch history)
    {
        GitResult result = Git.Run(history.Root, ["rev-parse", "--verify", "--quiet", $"refs/heads/{CheckHarness.HistoryRef}"], CancellationToken.None);
        return result.Succeeded ? result.FirstLine : null;
    }

    /// <summary>The tip's <c>stats/state.json</c>.</summary>
    public static StatsState State(HistoryBranch history) =>
        HistoryJson.ReadState(Blob(history, HistoryPaths.State) ?? throw new InvalidOperationException("No state.json."), HistoryPaths.State).Value
        ?? throw new InvalidOperationException("Invalid state.json.");

    /// <summary>The tip's shard for <paramref name="key"/>.</summary>
    public static StatsShard Shard(HistoryBranch history, string key)
    {
        string path = HistoryPaths.Shard(key);
        return HistoryJson.ReadShard(Blob(history, path) ?? throw new InvalidOperationException("No shard " + path), path, 100).Value
            ?? throw new InvalidOperationException("Invalid shard " + path);
    }

    /// <summary>Every file under <paramref name="folder"/>, by its history path.</summary>
    public static SortedDictionary<string, byte[]> ReadTree(string folder)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(folder, file).Replace('\\', '/')] = File.ReadAllBytes(file);
        return files;
    }

    /// <summary>Every file on the tip, by path.</summary>
    public static SortedDictionary<string, byte[]> TipTree(HistoryBranch history)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string path in history.Paths())
            files[path] = Blob(history, path)!;
        return files;
    }

    /// <summary>The tip's files with this CLI's version in <c>state.json</c> written as <c>0.0.0</c>, as the fixture holds it.</summary>
    public static SortedDictionary<string, byte[]> Normalized(SortedDictionary<string, byte[]> files)
    {
        if (files.TryGetValue(HistoryPaths.State, out byte[]? state))
        {
            string text = Encoding.UTF8.GetString(state).Replace(
                $"\"version\":\"{XpingApp.InformationalVersion}\"", "\"version\":\"0.0.0\"", StringComparison.Ordinal);
            files[HistoryPaths.State] = Encoding.UTF8.GetBytes(text);
        }

        return files;
    }

    /// <summary>Makes the branch a commit with exactly <paramref name="files"/>.</summary>
    public static void Seed(HistoryBranch history, IReadOnlyDictionary<string, byte[]> files) =>
        history.Seed([.. files.Select(file => (file.Key, Encoding.UTF8.GetString(file.Value)))]);
}

/// <summary>What one <c>compact</c> printed.</summary>
internal sealed record CompactRun(int ExitCode, string Output, string Error, IReadOnlyList<Diagnostic> Diagnostics)
{
    public string[] Lines => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string[] Codes => [.. Diagnostics.Select(diagnostic => diagnostic.Code)];

    public Diagnostic Single(string code) => Assert.Single(Diagnostics, diagnostic => diagnostic.Code == code);
}

/// <summary>
/// A verifier that skips the full fetch (Spec 041 §11.2): passes unless told otherwise, and records the
/// snapshot it was given.
/// </summary>
internal sealed class FakeVerifier(Func<IHistorySnapshot, Task<HistoryVerification?>>? verify = null) : IHistoryVerifier
{
    public List<IHistorySnapshot> Calls { get; } = [];

    public async Task<HistoryVerification?> VerifyAsync(
        IHistoryStore store, IHistorySnapshot upTo, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Calls.Add(upTo);
        return verify is null ? Passed(upTo.Version) : await verify(upTo);
    }

    /// <summary>A passing report for <paramref name="commit"/>.</summary>
    public static HistoryVerification Passed(string commit) =>
        new(Passed: true, NewerMajor: false, commit, LastGood: null, Commits: 0, Compactions: 0, Rebuilt: 0, Files: 0, [], [], []);
}

/// <summary>
/// Wraps a real verifier and keeps its reports, so a test can tell which stage refused: the plan's
/// guards give the same diagnostics as some verification results (Spec 041 §4.5, §4.6).
/// </summary>
internal sealed class RecordingVerifier(IHistoryVerifier inner) : IHistoryVerifier
{
    public List<HistoryVerification?> Reports { get; } = [];

    public async Task<HistoryVerification?> VerifyAsync(
        IHistoryStore store, IHistorySnapshot upTo, DateTimeOffset now, CancellationToken cancellationToken)
    {
        HistoryVerification? report = await inner.VerifyAsync(store, upTo, now, cancellationToken);
        Reports.Add(report);
        return report;
    }
}

/// <summary>
/// A store that fails or acts on cue around the compaction commit. Everything else goes to the inner
/// store, so the snapshot it returns is the inner store's.
/// </summary>
internal sealed class ScriptedCompactStore(IHistoryStore inner) : IHistoryStore, IAsyncDisposable
{
    public HistoryStoreFailure? OpenFailure { get; init; }

    public HistoryStoreFailure? CommitFailure { get; init; }

    /// <summary>Runs before the commit is delegated: another writer landing meanwhile.</summary>
    public Func<Task>? BeforeCommit { get; init; }

    public int Commits { get; private set; }

    public Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken) =>
        OpenFailure is { } failure
            ? throw new HistoryStoreException(failure, "scripted open failure")
            : inner.OpenAsync(cancellationToken);

    public Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("compact never appends.");

    public Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("compact never appends.");

    public async Task<CompactResult> CommitCompactionAsync(
        IHistorySnapshot basedOn, IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes, CancellationToken cancellationToken)
    {
        Commits++;
        if (CommitFailure is { } failure)
            throw new HistoryStoreException(failure, "scripted push failure");
        if (BeforeCommit is not null)
            await BeforeCommit();
        return await inner.CommitCompactionAsync(basedOn, changes, cancellationToken);
    }

    public ValueTask DisposeAsync() => inner is IAsyncDisposable disposable ? disposable.DisposeAsync() : ValueTask.CompletedTask;
}
