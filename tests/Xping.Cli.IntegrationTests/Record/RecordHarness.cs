// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Cli.Check;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.Record;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.History.Git;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Providers.Summary;
using Xping.Session.Models.Environments;
using Xping.Testing.Cli;
using Xping.Testing.Providers;
using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Record;

/// <summary>
/// Runs <c>record</c> in process (Spec 040 §11.2): a fake provider, a real repository and a history
/// branch in a local bare repository.
/// </summary>
internal static class RecordHarness
{
    public const string RunId = "5001";
    public const string WriterToken = "xping_writer_recordHarness";
    public const string JobToken = "ghs_jobToken_recordHarness";

    public static readonly DateTimeOffset JobStart = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The job's secrets: the API token and the writer credential.</summary>
    public static ProviderSecrets Secrets { get; } =
        new(new VcsCredential(JobToken), new VcsCredential(WriterToken), new VcsCredential(JobToken), []);

    /// <summary>A GitHub push to <c>main</c>, the default branch, with the writer credential, in job <paramref name="job"/>.</summary>
    public static ProviderContext Push(string sha, string job = "test", string? leg = null) => new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = RunEvent.Push,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Repository = "acme/shop",
        RunId = RunId,
        RunAttempt = 1,
        JobAttempt = "1",
        CommitSha = sha,
        Branch = "main",
        DefaultBranch = "main",
        JobStartedAt = JobStart,
        Job = new JobIdentity { Name = job, MatrixLeg = leg },
        Tokens = new TokenPresence(Api: true, HistoryWriter: true),
    };

    public static RecordOptions Options(params string[] results) =>
        new(results, Env: null, HistoryRef: null, ProviderChoice.Auto, FanIn: false, Sarif: null);

    /// <summary>Runs <c>record</c> once.</summary>
    public static async Task<RecordRun> RunAsync(
        string root,
        ProviderContext? context,
        RecordOptions options,
        IHistoryStoreFactory history,
        ProviderSecrets? secrets = null,
        IProviderApi? api = null,
        RecordLimits? limits = null,
        ResultServices? results = null,
        SummaryTarget? summary = null,
        GitRunner? git = null,
        IReadOnlyList<IRule>? rules = null,
        CancellationToken cancellationToken = default)
    {
        // The adapter stamps its own provider on the context it reads, so it takes the context's.
        var adapter = new FakeProviderAdapter(context?.Provider ?? SessionCiProvider.GitHub)
        {
            Active = context is not null,
            Context = context ?? new ProviderContext { Provider = SessionCiProvider.GitHub, Event = RunEvent.Push },
            Secrets = secrets ?? Secrets,
            Api = api ?? NoProviderApi.Instance,
            SummaryTarget = summary ?? new NoSummaryTarget("FAKE_SUMMARY", SummaryVariableProblem.Unset),
        };
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var providers = new ProviderContextSource(new FakeEnvironment(), [adapter], NullLogger<ProviderContextSource>.Instance);
        var cli = new CliContext(output, error, new StubWorkspace(root), new FakeReporter(), TimeProvider.System, providers)
        {
            History = history,
            Results = results ?? ResultServices.Default,
            Log = new RecordingLogger(),
        };

        // Codes aren't printed (Spec 034 §3): the pipeline keeps them.
        RecordPipeline pipeline = RecordPipeline.Create(cli, limits, git, rules);
        int exitCode = await pipeline.RunAsync(options, cancellationToken);
        return new RecordRun(exitCode, output.ToString(), error.ToString(), pipeline.Diagnostics);
    }

    /// <summary>A session file of this run's job (Spec 001), with one execution per test.</summary>
    public static string SessionJson(
        string job = "test", string? leg = null, int runAttempt = 1, string runId = RunId, string? startedAt = "2026-12-01T09:01:00Z",
        params (string Name, string Outcome)[] tests)
    {
        string key = "linux-x64/" + job + (leg is null ? string.Empty : "[" + leg + "]");
        string executions = string.Join(",\n", tests.Select(test => Execution(test.Name, test.Outcome)));
        return $$"""
            {
              "schemaVersion": "1.0",
              "producer": { "name": "xping-sdk-dotnet", "version": "2.0.0-alpha.1" },
              "sessionId": "{{Guid.NewGuid()}}",
              {{(startedAt is null ? string.Empty : $"\"startedAt\": \"{startedAt}\",")}}
              "state": "complete",
              "run": { "provider": "gitHub", "runId": "{{runId}}", "runAttempt": {{runAttempt.ToString(CultureInfo.InvariantCulture)}} },
              "environment": { "key": "{{key}}", "keySource": "auto", "runnerClass": { "os": "linux", "arch": "x64" }, "job": { "name": "{{job}}"{{(leg is null ? string.Empty : $", \"matrixLeg\": \"{leg}\"")}} } },
              "executions": [
            {{executions}}
              ]
            }
            """;
    }

    /// <summary>An execution with an FQN key, or a fingerprint key when <paramref name="name"/> is <c>fp:&lt;value&gt;</c>.</summary>
    public static string Execution(string name, string outcome)
    {
        string identity = name.StartsWith("fp:", StringComparison.Ordinal)
            ? $$"""{ "key": "{{name}}", "keyKind": "fingerprint", "fingerprint": "{{name[3..]}}", "fullyQualifiedName": "Shop.Tests.CartTests.Fingerprinted" }"""
            : $$"""{ "key": "fqn:Shop.Tests.CartTests.{{name}}", "keyKind": "fqn", "fullyQualifiedName": "Shop.Tests.CartTests.{{name}}" }""";
        return $$"""    { "identity": {{identity}}, "attempt": { "number": 1, "origin": "initial" }, "outcome": "{{outcome}}" }""";
    }

    /// <summary>Writes a result file into the working tree, untracked, as a test job leaves it.</summary>
    public static void Place(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}

/// <summary>What one <c>record</c> printed.</summary>
internal sealed record RecordRun(int ExitCode, string Output, string Error, IReadOnlyList<Diagnostic> Diagnostics)
{
    public string[] Lines => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string[] Codes => [.. Diagnostics.Select(diagnostic => diagnostic.Code)];

    public Diagnostic Single(string code) => Assert.Single(Diagnostics, diagnostic => diagnostic.Code == code);
}

/// <summary>
/// A store that fails on cue: the open, or the n-th append, throws a <see cref="HistoryStoreException"/>.
/// Everything else goes to the inner store.
/// </summary>
internal sealed class ScriptedHistoryStore(IHistoryStore inner) : IHistoryStore, IAsyncDisposable
{
    public HistoryStoreFailure? OpenFailure { get; init; }

    /// <summary>The 1-based append call that fails, and how.</summary>
    public (int Call, HistoryStoreFailure Failure)? AppendFailure { get; init; }

    public int Appends { get; private set; }

    public Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken) =>
        OpenFailure is { } failure
            ? throw new HistoryStoreException(failure, "scripted open failure")
            : inner.OpenAsync(cancellationToken);

    public Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("record appends in batches.");

    public Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, CancellationToken cancellationToken)
    {
        Appends++;
        return AppendFailure is { } failure && failure.Call == Appends
            ? throw new HistoryStoreException(failure.Failure, "scripted append failure")
            : inner.AppendRunsAsync(files, cancellationToken);
    }

    public Task<CompactResult> CommitCompactionAsync(
        IHistorySnapshot basedOn, IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("record never compacts.");

    public ValueTask DisposeAsync() => inner is IAsyncDisposable disposable ? disposable.DisposeAsync() : ValueTask.CompletedTask;
}

/// <summary>A provider API that records which lookups were asked for, and answers none.</summary>
internal sealed class CountingProviderApi : IProviderApi
{
    public List<string> Calls { get; } = [];

    public bool IsSupported => true;

    public Task<ApiLookup<RunTimes>> GetRunTimesAsync(CancellationToken ct)
    {
        Calls.Add("JobTimes");
        return NoProviderApi.Instance.GetRunTimesAsync(ct);
    }

    public Task<ApiLookup<string>> GetDefaultBranchAsync(CancellationToken ct)
    {
        Calls.Add("DefaultBranch");
        return NoProviderApi.Instance.GetDefaultBranchAsync(ct);
    }

    public Task<ApiLookup<PullRequestDetails>> GetPullRequestTextAsync(CancellationToken ct)
    {
        Calls.Add("PullRequestText");
        return NoProviderApi.Instance.GetPullRequestTextAsync(ct);
    }

    public Task<ApiLookup<PullRequestRef>> GetPullRequestOfRunAsync(CancellationToken ct)
    {
        Calls.Add("PullRequestOfRun");
        return NoProviderApi.Instance.GetPullRequestOfRunAsync(ct);
    }
}
