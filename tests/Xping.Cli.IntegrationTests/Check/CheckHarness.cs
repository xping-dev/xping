// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.History.Fold;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Reporters.Json;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Testing;
using Xping.Testing.Cli;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary>Runs <c>xping check</c> in process with a fake provider and a test history (Spec 038 §12.2).</summary>
internal static class CheckHarness
{
    public const string HistoryRef = "xping-history";
    public const string Token = "ghs_checkHarnessToken";

    /// <summary>A GitHub pull request #7 from <c>feature</c> into <c>main</c>, with the API token, not a fork.</summary>
    public static ProviderContext PullRequest(string baseSha, string headSha) => new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = RunEvent.PullRequest,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Repository = "acme/shop",
        RunId = "4242",
        RunAttempt = 1,
        CommitSha = headSha,
        Branch = "feature",
        DefaultBranch = "main",
        DiffBase = new DiffBase(baseSha, "main"),
        PullRequest = new PullRequestRef
        {
            Number = 7,
            BaseBranch = "main",
            HeadBranch = "feature",
            HeadSha = headSha,
            IsFork = false,
            Title = "Tidy the cart tests",
            Description = string.Empty,
        },
        Tokens = new TokenPresence(Api: true, HistoryWriter: false),
    };

    /// <summary>The job's secrets: the API token.</summary>
    public static ProviderSecrets Secrets { get; } = new(new VcsCredential(Token), null, new VcsCredential(Token), []);

    /// <summary>An active fake GitHub adapter for <paramref name="context"/>.</summary>
    public static FakeProviderAdapter Adapter(
        ProviderContext context, IVcsProvider? comments = null, string? summaryPath = null, ProviderSecrets? secrets = null) => new()
        {
            Active = true,
            Context = context,
            Secrets = secrets ?? Secrets,
            CommentClient = comments,
            SummaryTarget = summaryPath is null
                ? new Xping.Providers.Summary.NoSummaryTarget("FAKE_SUMMARY", Xping.Providers.Summary.SummaryVariableProblem.Unset)
                : new Xping.Providers.Summary.StepSummaryFile(summaryPath),
        };

    /// <summary>Runs <c>check</c> in <paramref name="root"/>.</summary>
    public static CheckRun Run(
        string root,
        IReadOnlyList<string> args,
        IReadOnlyList<ICiProviderAdapter>? adapters = null,
        IHistoryStoreFactory? history = null,
        Action<IServiceCollection>? configure = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(
            ["check", .. args],
            output,
            error,
            configureServices: services =>
            {
                services.AddSingleton<IWorkspace>(new StubWorkspace(root));
                foreach (ICiProviderAdapter adapter in adapters ?? [])
                    services.AddSingleton(adapter);
                if (history is not null)
                    services.AddSingleton(history);
                configure?.Invoke(services);
            });
        return new CheckRun(exitCode, output.ToString(), error.ToString());
    }

    public static CheckResult Read(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return CheckResultReader.Read(stream).Result ?? throw new InvalidOperationException("Not a check result: " + json);
    }

    /// <summary>The result as <see cref="CheckResultJson.ForComparison"/> writes it.</summary>
    public static string Comparable(string json)
    {
        using var stream = new MemoryStream();
        CheckResultJson.Write(CheckResultJson.ForComparison(Read(json)), stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string[] Codes(CheckResult result) => [.. result.Diagnostics.Select(d => d.Code)];
}

/// <summary>What one <c>check</c> printed.</summary>
internal sealed record CheckRun(int ExitCode, string Output, string Error)
{
    public CheckResult Result => CheckHarness.Read(Output);
}

/// <summary>
/// A history branch in a local bare repository, written with Spec 006's writer through the git
/// store (Spec 026), so <c>check</c> reads it through the real store and view.
/// </summary>
internal sealed class HistoryBranch : IDisposable
{
    public static readonly DateTimeOffset Day0 = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    private static readonly HistoryProducer Producer = new(ProducerInfo.XpingName, "0.0.0");
    private static readonly GitRunner Git = new();

    private readonly TempDirectory _folder = new();
    private int _runs;

    private HistoryBranch()
    {
        Root = Path.Combine(_folder.Path, "history.git");
        Run(_folder.Path, "init", "--bare", "-q", Root);
        Run(Root, "config", "uploadpack.allowFilter", "true");
        Run(Root, "config", "uploadpack.allowAnySHA1InWant", "true");
    }

    public string Root { get; }

    public Uri Url => new(Root);

    public static HistoryBranch Create() => new();

    /// <summary>A store over the branch: read-only, as <c>check</c> opens it.</summary>
    /// <param name="writable">Whether it writes.</param>
    /// <param name="time">The clock its commits are dated with; the system's by default.</param>
    public GitHistoryStore Store(bool writable = false, TimeProvider? time = null) => GitHistoryStore.Remote(
        Git,
        new GitHistoryStoreOptions(
            new GitHistoryRemote(Url, null, null, []),
            CheckHarness.HistoryRef,
            writable,
            Producer,
            time ?? TimeProvider.System,
            (_, _) => Task.CompletedTask,
            () => 0.5));

    /// <summary>One default-branch run in <paramref name="environment"/>, an hour after the last.</summary>
    public RunFile NewRun(string environment, params RunTest[] tests)
    {
        int n = ++_runs;
        DateTimeOffset startedAt = Day0.AddHours(n);
        return new RunFile
        {
            Producer = Producer,
            Run = new RunInfo
            {
                Provider = SessionCiProvider.GitHub,
                Repository = "acme/shop",
                RunId = n.ToString("D5", CultureInfo.InvariantCulture),
                JobAttempt = "1",
                CommitSha = new string('a', 40),
                Branch = "main",
                StartedAt = startedAt,
                RecordedAt = startedAt.AddMinutes(5),
            },
            Environment = new SessionEnvironment { Key = environment, KeySource = EnvironmentKeySource.Override },
            Tests = tests,
        };
    }

    public static RunTest Pass(string key, double ms) => new() { Key = key, Outcome = RunOutcome.Pass, DurationMs = ms };

    public static RunTest Fail(string key) => new()
    {
        Key = key,
        Outcome = RunOutcome.Fail,
        Attempts = [new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Fail, DurationMs = 5 }],
    };

    public static RunTest Flaky(string key, double ms) => new()
    {
        Key = key,
        Outcome = RunOutcome.Flaky,
        DurationMs = ms,
        Attempts =
        [
            new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Fail, DurationMs = 5 },
            new RunAttempt { Number = 2, Origin = AttemptOrigin.FrameworkRetry, Outcome = AttemptOutcome.Pass, DurationMs = ms },
        ],
    };

    /// <summary>Appends the runs as pending run files.</summary>
    /// <param name="runs">The runs.</param>
    /// <param name="cancellationToken">Cancels the append.</param>
    /// <param name="time">The clock for a new branch's <c>meta.json</c>; the system's by default.</param>
    public async Task AppendAsync(IEnumerable<RunFile> runs, CancellationToken cancellationToken, TimeProvider? time = null)
    {
        await using GitHistoryStore store = Store(writable: true, time);
        foreach (RunFile[] chunk in runs.Chunk(100))
        {
            await store.AppendRunsAsync(
                [.. chunk.Select(run => KeyValuePair.Create(RunFileNames.Path(run), (ReadOnlyMemory<byte>)HistoryJson.Write(run)))],
                cancellationToken);
        }
    }

    /// <summary>Folds every pending run into shards (Spec 006 §10), as <c>compact</c> does, a year after <see cref="Day0"/>.</summary>
    public Task CompactAsync(CancellationToken cancellationToken) => CompactAsync(null, cancellationToken);

    /// <summary>Folds every pending run into shards (Spec 006 §10), as <c>compact</c> does, at <paramref name="now"/>.</summary>
    public async Task CompactAsync(DateTimeOffset? now, CancellationToken cancellationToken)
    {
        await using GitHistoryStore store = Store(writable: true);
        IHistorySnapshot snapshot = (await store.OpenAsync(cancellationToken))!;
        CompactionPlan plan = await HistoryCompaction.PlanAsync(
            snapshot,
            new HistoryOptions { Producer = Producer, Window = 100, RetainDays = 3650 },
            now ?? Day0.AddDays(365),
            cancellationToken);
        if (plan.Refused)
            throw new InvalidOperationException(string.Join("; ", plan.Diagnostics.Select(d => d.Message)));
        await store.CommitCompactionAsync(snapshot, plan.Changes(), cancellationToken);
    }

    /// <summary>Copies the branch into <paramref name="repo"/> as <c>refs/remotes/origin/xping-history</c>.</summary>
    public void FetchInto(TempGitRepo repo) =>
        repo.Run("fetch", "-q", Url.AbsoluteUri, $"refs/heads/{CheckHarness.HistoryRef}:refs/remotes/origin/{CheckHarness.HistoryRef}");

    /// <summary>The paths on the history branch's tip; empty when there is no branch.</summary>
    public IReadOnlyList<string> Paths()
    {
        GitResult result = Git.Run(Root, ["ls-tree", "-r", "--name-only", $"refs/heads/{CheckHarness.HistoryRef}"], CancellationToken.None);
        return result.Succeeded ? result.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries) : [];
    }

    /// <summary>One file on the tip, as text.</summary>
    public string Show(string path)
    {
        GitResult result = Git.Run(Root, ["show", $"refs/heads/{CheckHarness.HistoryRef}:{path}"], CancellationToken.None);
        return result.Succeeded ? result.OutputText : throw new InvalidOperationException($"git show {path}: {result.Error}");
    }

    /// <summary>The number of commits on the branch; 0 when there is none.</summary>
    public int Commits()
    {
        GitResult result = Git.Run(Root, ["rev-list", "--count", $"refs/heads/{CheckHarness.HistoryRef}"], CancellationToken.None);
        return result.Succeeded ? int.Parse(result.FirstLine, CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>Makes the branch a commit with exactly these files, whatever they are.</summary>
    public void Seed(params (string Path, string Text)[] files)
    {
        using TempGitRepo seed = TempGitRepo.Init();
        seed.Commit("seed", files);
        seed.Run("push", "-q", "--force", Url.AbsoluteUri, $"HEAD:refs/heads/{CheckHarness.HistoryRef}");
    }

    /// <summary>A commit on the tip made by hand, as someone with the writer credential could push it.</summary>
    /// <returns>The pushed commit.</returns>
    public string PushEdits(params (string Path, string Text)[] files) => PushCommit(work => work.Commit("edit", files));

    /// <summary>A commit on the tip made by hand; <paramref name="change"/> makes exactly one commit.</summary>
    /// <returns>The pushed commit.</returns>
    public string PushCommit(Action<TempGitRepo> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        using TempGitRepo work = TempGitRepo.Init();
        work.Run("fetch", "-q", Url.AbsoluteUri, $"refs/heads/{CheckHarness.HistoryRef}:refs/heads/edit");
        work.Run("checkout", "-q", "edit");
        change(work);
        work.Run("push", "-q", Url.AbsoluteUri, $"edit:refs/heads/{CheckHarness.HistoryRef}");
        return work.Head();
    }

    public void Dispose() => _folder.Dispose();

    private static void Run(string directory, params string[] args)
    {
        GitResult result = Git.Run(directory, args, CancellationToken.None);
        if (!result.Succeeded)
            throw new InvalidOperationException($"git {string.Join(' ', args)}: {result.Error}");
    }
}

/// <summary>
/// Opens a store the test chose (Spec 038 §9): the adapter can't name a <c>file://</c> remote.
/// Records each open.
/// </summary>
internal sealed class TestHistoryFactory(Func<IHistoryStore?> open) : IHistoryStoreFactory
{
    public int Opens { get; private set; }

    public HistoryStoreOpening OpenForRead(
        ProviderResolution provider, string historyRef, string repoRoot, bool local, CancellationToken cancellationToken)
    {
        Opens++;
        return open() is { } store
            ? HistoryStoreOpening.Opened(store, null)
            : HistoryStoreOpening.WithoutHistory(DiagnosticCodes.Create(DiagnosticCodes.HistoryUnavailable, "History is unavailable: the test has no store."));
    }

    /// <summary>The same store, for <c>history verify</c> (Spec 084 §5); none is a missing remote.</summary>
    public HistoryStoreOpening OpenForVerify(
        ProviderResolution provider, string historyRef, string repoRoot, CancellationToken cancellationToken)
    {
        Opens++;
        return open() is { } store
            ? HistoryStoreOpening.Opened(store, null)
            : HistoryStoreOpening.Refused(HistoryRefusalKind.NoRemote, "the test has no store");
    }

    /// <summary>The same store, for <c>record</c> (Spec 040 §8); none is a missing remote.</summary>
    public HistoryStoreOpening OpenForWrite(
        ProviderResolution provider, string historyRef, string repoRoot, CancellationToken cancellationToken)
    {
        Opens++;
        return open() is { } store
            ? HistoryStoreOpening.Opened(store, null)
            : HistoryStoreOpening.Refused(HistoryRefusalKind.NoRemote, "the test has no store");
    }
}

/// <summary>A store that records every path read through its snapshots.</summary>
internal sealed class RecordingHistoryStore(IHistoryStore inner) : IHistoryStore, IAsyncDisposable
{
    public List<string> Read { get; } = [];

    public async Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken) =>
        await inner.OpenAsync(cancellationToken) is { } snapshot ? new Snapshot(snapshot, Read) : null;

    public Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("check never writes history.");

    public Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("check never writes history.");

    public Task<CompactResult> CommitCompactionAsync(
        IHistorySnapshot basedOn, IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("check never writes history.");

    public ValueTask DisposeAsync() => inner is IAsyncDisposable disposable ? disposable.DisposeAsync() : ValueTask.CompletedTask;

    private sealed class Snapshot(IHistorySnapshot inner, List<string> read) : IHistorySnapshot
    {
        public string Version => inner.Version;

        public IReadOnlyList<string> List(string prefix) => inner.List(prefix);

        public Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken)
        {
            read.Add(path);
            return inner.ReadAsync(path, cancellationToken);
        }

        public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
        {
            read.AddRange(paths);
            return inner.ReadManyAsync(paths, cancellationToken);
        }
    }
}

/// <summary>A comment client whose every call throws: a bug in the client, not a failed call.</summary>
internal sealed class ThrowingVcsProvider : IVcsProvider
{
    public SessionCiProvider Provider => SessionCiProvider.GitHub;

    public Task<VcsCallResult<VcsRepositoryRef>> ResolveRepositoryAsync(VcsRepositoryRef repo, VcsCredential credential, CancellationToken ct) =>
        throw new InvalidOperationException("comment client broke");

    public Task<VcsCallResult<VcsCommentRef>> CreateCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, string body, VcsCredential credential, CancellationToken ct) =>
        throw new InvalidOperationException("comment client broke");

    public Task<VcsCallResult> UpdateCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, VcsCommentRef comment, string body, VcsCredential credential, CancellationToken ct) =>
        throw new InvalidOperationException("comment client broke");

    public Task<VcsCallResult<VcsComment?>> FindOwnCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, string marker, VcsCredential credential, CancellationToken ct) =>
        throw new InvalidOperationException("comment client broke");
}
