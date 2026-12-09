// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.Backfill;
using Xping.Cli.Check;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.Pipeline;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Runs;
using Xping.Providers;
using Xping.Providers.Backfill;
using Xping.Providers.Comments;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Testing;
using Xping.Testing.Cli;
using Xping.Testing.Providers;
using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Backfill;

/// <summary>
/// Runs <c>backfill</c> in process (Spec 052 §12.2): a fake provider whose source holds runs and jobs
/// in memory, a real repository, a history branch in a local bare repository and a fixed clock.
/// </summary>
internal static class BackfillHarness
{
    public const string WriterToken = "xping_writer_backfillHarness";
    public const string JobToken = "ghs_jobToken_backfillHarness";

    /// <summary>When every backfill runs.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The first fixture run's start; run n starts n hours later.</summary>
    public static readonly DateTimeOffset Day0 = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

    public static readonly string JUnit = File.ReadAllText(RepositoryPaths.Combine("samples", "results", "junit", "generic", "basic.xml"));

    public static readonly string Truncated = File.ReadAllText(RepositoryPaths.Combine("samples", "results", "junit", "invalid", "truncated.xml"));

    public static ProviderSecrets Secrets { get; } =
        new(new VcsCredential(JobToken), new VcsCredential(WriterToken), new VcsCredential(JobToken), []);

    /// <summary>A manual run on <c>main</c>, the default branch, with the writer credential.</summary>
    public static ProviderContext Manual(string sha, SessionCiProvider provider = SessionCiProvider.GitHub) => new()
    {
        Provider = provider,
        Event = RunEvent.Manual,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Repository = "acme/shop",
        RunId = "99001",
        RunAttempt = 1,
        JobAttempt = "1",
        CommitSha = sha,
        Branch = "main",
        DefaultBranch = "main",
        Job = new JobIdentity { Name = "backfill" },
        Tokens = new TokenPresence(Api: true, HistoryWriter: true),
    };

    public static BackfillOptions Options(
        DateTimeOffset? since = null, int? maxRuns = null, bool dryRun = false, BackfillSourceOptions? sourceOptions = null) =>
        new(since, maxRuns, HistoryRef: null, ProviderChoice.Auto, dryRun, sourceOptions ?? BackfillSourceOptions.None);

    /// <summary>The commit of fixture run <paramref name="n"/>.</summary>
    public static string Sha(int n) => n.ToString("x", CultureInfo.InvariantCulture).PadLeft(40, '0');

    /// <summary>The run id of fixture run <paramref name="n"/>.</summary>
    public static string RunId(int n) => (1000 + n).ToString(CultureInfo.InvariantCulture);

    /// <summary>Fixture run <paramref name="n"/>: a push on <c>main</c>, started <paramref name="n"/> hours after <see cref="Day0"/>.</summary>
    public static BackfillRun Run(int n, SessionCiProvider provider = SessionCiProvider.GitHub) => new(
        new RunContext
        {
            Provider = provider,
            Repository = "acme/shop",
            RunId = RunId(n),
            CommitSha = Sha(n),
            Branch = "main",
        },
        RunEvent.Push,
        Day0.AddHours(n),
        "run-" + n.ToString(CultureInfo.InvariantCulture));

    /// <summary>A job of run attempt <paramref name="runAttempt"/> on Linux x64, whose key the source rebuilt exactly.</summary>
    public static BackfillJob Job(
        string name = "test", int? runAttempt = 1, string jobAttempt = "1", DateTimeOffset? startedAt = null, bool exact = true) => new(
        runAttempt,
        jobAttempt,
        startedAt,
        new JobIdentity { Name = name },
        RunnerFacts.Unknown with { Os = RunnerOs.Linux, Arch = RunnerArch.X64 },
        exact,
        "job-" + name + "-" + jobAttempt);

    /// <summary>Runs <c>backfill</c> once at <see cref="Now"/>.</summary>
    public static async Task<BackfillRunResult> RunAsync(
        string root,
        ProviderContext? context,
        BackfillOptions options,
        IHistoryStoreFactory history,
        BackfillSourceResult source,
        BackfillLimits? limits = null,
        CancellationToken cancellationToken = default)
    {
        var adapter = new FakeProviderAdapter(context?.Provider ?? SessionCiProvider.GitHub)
        {
            Active = context is not null,
            Context = context ?? new ProviderContext { Provider = SessionCiProvider.GitHub, Event = RunEvent.Manual },
            Secrets = Secrets,
            Api = NoProviderApi.Instance,
            BackfillSourceResult = source,
        };
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var providers = new ProviderContextSource(new FakeEnvironment(), [adapter], NullLogger<ProviderContextSource>.Instance);
        var time = new FakeTimeProvider(Now);
        var cli = new CliContext(output, error, new StubWorkspace(root), new FakeReporter(), time, providers) { History = history, Log = new RecordingLogger() };

        GitRunner git = new();
        BackfillPipeline pipeline = new(
            cli,
            new ProviderStage(cli),
            git,
            new GitChangeSource(git),
            ResultServices.Default.Reader(),
            history,
            _ => new HttpClient(),
            time,
            limits);
        int exitCode = await pipeline.RunAsync(options, cancellationToken);
        return new BackfillRunResult(exitCode, output.ToString(), error.ToString(), pipeline.Diagnostics, adapter);
    }
}

/// <summary>What one <c>backfill</c> printed.</summary>
internal sealed record BackfillRunResult(
    int ExitCode, string Output, string Error, IReadOnlyList<Diagnostic> Diagnostics, FakeProviderAdapter Adapter)
{
    public string[] Lines => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string[] Codes => [.. Diagnostics.Select(diagnostic => diagnostic.Code)];

    public string Summary => Lines.Last(line => line.StartsWith("Backfill ", StringComparison.Ordinal));

    public Diagnostic Single(string code) => Assert.Single(Diagnostics, diagnostic => diagnostic.Code == code);
}

/// <summary>One job the fake source holds: what its fetch gives, and the files it writes.</summary>
/// <param name="Job">The job.</param>
/// <param name="State">The fetch's state.</param>
/// <param name="Files">The result files written on <see cref="BackfillFetchState.Fetched"/>, by name.</param>
internal sealed record FakeJob(BackfillJob Job, BackfillFetchState State, params (string Name, string Text)[] Files)
{
    /// <summary>A job whose fetch writes the JUnit sample.</summary>
    public static FakeJob WithJUnit(BackfillJob job) => new(job, BackfillFetchState.Fetched, ("results.xml", BackfillHarness.JUnit));
}

/// <summary>
/// A source over runs and jobs in memory (Spec 052 §12.2). Lists newest first, within the query's
/// range unless told otherwise; counts the calls; can fail or act on cue.
/// </summary>
internal sealed class FakeBackfillSource(SessionCiProvider provider = SessionCiProvider.GitHub) : IBackfillSource
{
    private readonly List<(BackfillRun Run, IReadOnlyList<FakeJob> Jobs)> _runs = [];

    public SessionCiProvider Provider { get; } = provider;

    /// <summary>Whether the listing keeps only runs in the query's range, as a real source does.</summary>
    public bool FilterRange { get; init; } = true;

    /// <summary>Thrown by the n-th <see cref="ListJobsAsync"/> call (1-based), when set.</summary>
    public Func<int, Exception?>? ListJobsFailure { get; set; }

    /// <summary>Runs before each fetch: another writer landing meanwhile, or a cancel.</summary>
    public Func<BackfillJob, Task>? BeforeFetch { get; set; }

    public List<BackfillQuery> Queries { get; } = [];

    public List<BackfillRun> JobListings { get; } = [];

    public List<string> Directories { get; } = [];

    public int Fetches { get; private set; }

    public FakeBackfillSource Add(BackfillRun run, params FakeJob[] jobs)
    {
        _runs.Add((run, jobs));
        return this;
    }

    /// <summary>Runs 1 to <paramref name="count"/>, each one job with the JUnit sample.</summary>
    public FakeBackfillSource AddRuns(int count, int first = 1)
    {
        for (int n = first; n < first + count; n++)
            Add(BackfillHarness.Run(n, Provider), FakeJob.WithJUnit(BackfillHarness.Job()));
        return this;
    }

    public BackfillSourceResult Result() => BackfillSourceResult.Available(this);

    public async IAsyncEnumerable<BackfillRun> ListRunsAsync(BackfillQuery query, [EnumeratorCancellation] CancellationToken ct)
    {
        Queries.Add(query);
        foreach ((BackfillRun run, _) in _runs.OrderByDescending(run => run.Run.RunStartedAt))
        {
            if (FilterRange && run.RunStartedAt is { } started && (started < query.Since || started >= query.Until))
                continue;
            await Task.Yield();
            yield return run;
        }
    }

    public Task<IReadOnlyList<BackfillJob>> ListJobsAsync(BackfillRun run, CancellationToken ct)
    {
        JobListings.Add(run);
        if (ListJobsFailure?.Invoke(JobListings.Count) is { } failure)
            throw failure;
        return Task.FromResult<IReadOnlyList<BackfillJob>>([.. Jobs(run).Select(job => job.Job)]);
    }

    public async Task<BackfillFetch> FetchAsync(BackfillJob job, string directory, CancellationToken ct)
    {
        Fetches++;
        Directories.Add(directory);
        if (BeforeFetch is not null)
            await BeforeFetch(job);
        ct.ThrowIfCancellationRequested();

        FakeJob fake = _runs.SelectMany(run => run.Jobs).First(candidate => ReferenceEquals(candidate.Job, job));
        if (fake.State == BackfillFetchState.Fetched)
        {
            foreach ((string name, string text) in fake.Files)
                await File.WriteAllTextAsync(Path.Combine(directory, name), text, new UTF8Encoding(false), ct);
        }

        return new BackfillFetch(fake.State, fake.State == BackfillFetchState.Fetched ? null : "scripted " + fake.State);
    }

    private IReadOnlyList<FakeJob> Jobs(BackfillRun run) => _runs.First(candidate => ReferenceEquals(candidate.Run, run)).Jobs;
}
