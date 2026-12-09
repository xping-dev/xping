// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Xping.Analyzers.CSharp;
using Xping.Cli.Check;
using Xping.Cli.IntegrationTests.Check;
using Xping.Cli.Record;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Results;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Providers.Summary;
using Xping.Session.Identity;
using Xping.Testing;

using static Xping.Cli.IntegrationTests.Record.RecordHarness;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Record;

/// <summary><c>xping record</c> end to end (Spec 040 §11.2), over a history branch in a local bare repository.</summary>
public sealed class RecordTests : IDisposable
{
    private static readonly string JUnit = RepositoryPaths.Combine("samples", "results", "junit", "generic", "basic.xml");
    private static readonly string DotNetJUnit = RepositoryPaths.Combine("samples", "results", "junit", "junitxml-logger", "mstest4.xml");
    private static readonly string Truncated = RepositoryPaths.Combine("samples", "results", "junit", "invalid", "truncated.xml");
    private static readonly string FullSession = RepositoryPaths.Combine("samples", "sessions", "v1", "full.json");

    private readonly TempGitRepo _repo;
    private readonly HistoryBranch _history;
    private readonly string _head;

    public RecordTests()
    {
        _repo = TempGitRepo.Init();
        _head = _repo.Commit("init", ("README.md", "# shop\n"));
        _history = HistoryBranch.Create();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RecordOptions Results => Options("out/*");

    public void Dispose()
    {
        _repo.Dispose();
        _history.Dispose();
    }

    private TestHistoryFactory Factory() => new(() => _history.Store(writable: true));

    private void Place(string name, string text) => RecordHarness.Place(_repo.Root, "out/" + name, text);

    private Task<RecordRun> RecordAsync(
        ProviderContext? context,
        RecordOptions? options = null,
        TestHistoryFactory? history = null,
        ProviderSecrets? secrets = null,
        IProviderApi? api = null,
        RecordLimits? limits = null,
        ResultServices? results = null,
        SummaryTarget? summary = null) =>
        RunAsync(_repo.Root, context, options ?? Results, history ?? Factory(), secrets, api, limits, results, summary, cancellationToken: Ct);

    private string[] RunFiles() => [.. _history.Paths().Where(path => path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))];

    private RunFile RunFile(string path) =>
        HistoryJson.ReadRun(Encoding.UTF8.GetBytes(_history.Show(path)), path).Value
        ?? throw new InvalidOperationException("Not a run file: " + path);

    // ---- Breakdown acceptance ----

    [Fact]
    public async Task TwoParallelRecordsBothLand()
    {
        RecordHarness.Place(_repo.Root, "a/session.json", SessionJson(job: "unit", tests: [("AddsItem", "passed")]));
        RecordHarness.Place(_repo.Root, "b/session.json", SessionJson(job: "integration", tests: [("Checkout", "passed")]));

        // Two jobs of one run, each with its own store over one remote (Spec 026 §2).
        RecordRun[] runs = await Task.WhenAll(
            RunAsync(_repo.Root, Push(_head, job: "unit"), Options("a/*"), Factory(), cancellationToken: Ct),
            RunAsync(_repo.Root, Push(_head, job: "integration"), Options("b/*"), Factory(), cancellationToken: Ct));

        Assert.All(runs, run => Assert.Equal(ExitCodes.Success, run.ExitCode));
        Assert.Equal(2, RunFiles().Length);
    }

    [Fact]
    public async Task APullRequestRefusesWithXPD056AndExit2()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        TestHistoryFactory history = Factory();

        RecordRun run = await RecordAsync(PullRequest(), history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "History is written only from default-branch runs; this is a pullRequest run.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Equal(0, history.Opens);
        Assert.Empty(run.Output);
    }

    // ---- §5's refusals ----

    [Fact]
    public async Task NoContextRefuses()
    {
        RecordRun run = await RecordAsync(context: null);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal("record runs only in CI: no CI provider detected.", run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Contains("record runs only in CI", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProviderNoneRefuses()
    {
        RecordRun run = await RecordAsync(Push(_head), Results with { Provider = ProviderChoice.None });

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal("record runs only in CI: --provider none turns CI off.", run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task APushToAnotherBranchRefuses()
    {
        RecordRun run = await RecordAsync(Push(_head) with { Branch = "release" });

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "History is written only from the default branch `main`; this run is on `release`.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task AGateRefusalIsScrubbedOfTheJobsSecrets()
    {
        // Unique, so no earlier test registered it: only this run's provider read can.
        string token = "xping_writer_" + Guid.NewGuid().ToString("N");

        RecordRun run = await RecordAsync(
            Push(_head) with { Branch = "release-" + token },
            secrets: new ProviderSecrets(new VcsCredential(JobToken), new VcsCredential(token), new VcsCredential(JobToken), []));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.DoesNotContain(token, run.Single(DiagnosticCodes.HistoryWriteRefused).Message, StringComparison.Ordinal);
        Assert.DoesNotContain(token, run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATagRunRefuses()
    {
        RecordRun run = await RecordAsync(Push(_head) with { Event = RunEvent.Other, Branch = null });

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "History is written only from default-branch runs; this is a other run.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task AnUnknownDefaultBranchRefuses()
    {
        RecordRun run = await RecordAsync(Push(_head) with { DefaultBranch = null });

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        string message = run.Single(DiagnosticCodes.HistoryWriteRefused).Message;
        Assert.StartsWith("The default branch is unknown, so record can't tell whether this run may write history.", message, StringComparison.Ordinal);
        Assert.Contains("GITHUB_TOKEN", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoWriterTokenRefusesAndNeverUsesTheJobToken()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        TestHistoryFactory history = Factory();

        RecordRun run = await RecordAsync(
            Push(_head) with { Tokens = new TokenPresence(Api: true, HistoryWriter: false) },
            history: history,
            secrets: new ProviderSecrets(new VcsCredential(JobToken), null, new VcsCredential(JobToken), []));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "XPING_HISTORY_TOKEN is not set. record writes history only with the writer credential, never the job token.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Equal(0, history.Opens);
        Assert.Empty(_history.Paths());
    }

    [Fact]
    public async Task ANewerHistoryRefuses()
    {
        string meta = Encoding.UTF8.GetString(HistoryJson.Write(Meta())).Replace("\"1.0\"", "\"2.0\"", StringComparison.Ordinal);
        _history.Seed((HistoryPaths.Meta, meta));
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.HistoryVersionUnsupported, run.Codes);
        Assert.Equal(
            "History on `xping-history` was written by a newer Xping; upgrade to record.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Equal([HistoryPaths.Meta], _history.Paths());
    }

    [Fact]
    public async Task AnInvalidMetaRefuses()
    {
        _history.Seed((HistoryPaths.Meta, "{"));
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.HistoryFileInvalid, run.Codes);
        Assert.Equal(
            "History on `xping-history` has an invalid meta.json; record writes nothing into it.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task ARunWithoutAStartTimeRefuses()
    {
        Place("session.json", SessionJson(startedAt: null, tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head) with { JobStartedAt = null, RunStartedAt = null });

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "Run not recorded (`linux-x64/test`): no start time is known: no job or run start from the provider, and no result file has one.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Empty(_history.Paths());
    }

    [Fact]
    public async Task ABranchWithoutMetaIsNeverWritten()
    {
        _history.Seed(("README.md", "not history\n"));
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith(
            "Branch `xping-history` exists and isn't Xping history (no meta.json); record never writes into it.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message,
            StringComparison.Ordinal);
        Assert.Equal(["README.md"], _history.Paths());
    }

    [Fact]
    public async Task ARefusedRunReadsNoConfigAndWritesNoBaseReport()
    {
        _repo.Commit("config", (".xping.yml", "schemaVersion: \"1.0\"\npolcy:\n  default: warn\n"));
        string codeQuality = CodeQualityPath();

        RecordRun run = await RecordAsync(
            PullRequest() with { Provider = SessionCiProvider.GitLab },
            Results with { Sarif = "base.sarif" },
            summary: new CodeQualityFile(codeQuality));

        // §4.2: the gate runs before the config read. §4.4: a PR job never makes the target branch's base.
        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryWriteRefused], run.Codes);
        Assert.False(File.Exists(codeQuality));
        Assert.False(File.Exists(Path.Combine(_repo.Root, "base.sarif")));
    }

    // ---- Config, branch and output ----

    [Fact]
    public async Task ConfigComesFromHeadNotTheWorkingTree()
    {
        // Uncommitted: a build step may have changed it.
        await File.WriteAllTextAsync(Path.Combine(_repo.Root, ".xping.yml"), "schemaVersion: \"1.0\"\nhistory:\n  ref: other\n", Ct);
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(RunFiles());
    }

    [Fact]
    public async Task TheFirstRecordCreatesTheBranch()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed"), ("Removes", "failed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Severity != DiagnosticSeverity.Info);
        string path = Assert.Single(RunFiles());
        Assert.Contains(HistoryPaths.Meta, _history.Paths());
        Assert.Equal([$"Recorded {path} (linux-x64/test): 2 tests, 1 failed."], run.Lines);
        Assert.StartsWith($"runs/{_head}-{RunId}-1-", path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASecondRecordOfTheSameJobIsXPD057AndExit0()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        await RecordAsync(Push(_head));

        RecordRun again = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, again.ExitCode);
        Assert.Contains(RunFiles()[0], again.Single(DiagnosticCodes.RunAlreadyRecorded).Message, StringComparison.Ordinal);
        Assert.Empty(again.Output);
        Assert.Single(RunFiles());
    }

    [Fact]
    public async Task GitHubLegsWithoutEnvCollideWithAHint()
    {
        // GitHub names no matrix leg: both legs get one key and one path.
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        await RecordAsync(Push(_head));
        await File.WriteAllTextAsync(Path.Combine(_repo.Root, "out", "session.json"), SessionJson(tests: [("Removes", "passed")]), Ct);

        RecordRun second = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, second.ExitCode);
        Assert.EndsWith(" Pass --env with the matrix values on each leg.", second.Single(DiagnosticCodes.RunAlreadyRecorded).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LegsWithEnvGetTwoFiles()
    {
        File.Copy(JUnit, Path.Combine(Directory.CreateDirectory(Path.Combine(_repo.Root, "out")).FullName, "junit.xml"));

        RecordRun windows = await RecordAsync(Push(_head), Results with { Env = "windows" });
        RecordRun linux = await RecordAsync(Push(_head), Results with { Env = "linux" });

        Assert.Equal(ExitCodes.Success, windows.ExitCode);
        Assert.Equal(ExitCodes.Success, linux.ExitCode);
        Assert.Equal(2, RunFiles().Length);
        Assert.Equal(["linux", "windows"], RunFiles().Select(path => RunFile(path).Environment.Job?.MatrixLeg).Order());
    }

    // ---- §7.1: own job or fan-in ----

    [Fact]
    public async Task AFanInJobRecordsEachLegUnderItsOwnKey()
    {
        Place("a.json", SessionJson(leg: "a", tests: [("AddsItem", "passed")]));
        Place("b.json", SessionJson(leg: "b", tests: [("AddsItem", "failed")]));

        RecordRun run = await RecordAsync(Push(_head, job: "record"), Results with { FanIn = true });

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(["linux-x64/test[a]", "linux-x64/test[b]"], RunFiles().Select(path => RunFile(path).Environment.Key).Order());
        Assert.Equal(2, run.Lines.Length);
    }

    [Fact]
    public async Task WithoutFanInOtherJobsAreXPD060()
    {
        Place("a.json", SessionJson(leg: "a", tests: [("AddsItem", "passed")]));
        Place("b.json", SessionJson(leg: "b", tests: [("AddsItem", "failed")]));
        TestHistoryFactory history = Factory();

        RecordRun run = await RecordAsync(Push(_head, job: "record"), history: history);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            "Left out 2 environments of other jobs: `test`. Pass --fan-in if this job records other jobs' results, or --results with this job's own folder.",
            run.Single(DiagnosticCodes.OtherJobsNotRecorded).Message);
        Assert.Equal("Nothing recorded: every result belongs to another job (XPD060).", run.Single(DiagnosticCodes.NothingRecorded).Message);
        Assert.Equal(0, history.Opens);
        Assert.Empty(_history.Paths());
    }

    [Fact]
    public async Task ASiblingsSessionsAreNotWritten()
    {
        Place("own.json", SessionJson(job: "test", tests: [("AddsItem", "passed")]));
        Place("sibling.json", SessionJson(job: "lint", tests: [("Lints", "passed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Contains("`lint`", run.Single(DiagnosticCodes.OtherJobsNotRecorded).Message, StringComparison.Ordinal);
        Assert.Equal("test", RunFile(Assert.Single(RunFiles())).Environment.Job?.Name);
    }

    // ---- §4.8: batches ----

    [Fact]
    public async Task AFanInOverTheBatchLimitIsSplit()
    {
        Place("a.json", SessionJson(leg: "a", tests: [("AddsItem", "passed")]));
        Place("b.json", SessionJson(leg: "b", tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head), Results with { FanIn = true }, limits: new RecordLimits(1, AppendLimitsBytes));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(2, RunFiles().Length);
        Assert.Equal(2, _history.Commits());
    }

    [Fact]
    public async Task AFailedSecondBatchKeepsTheFirst()
    {
        Place("a.json", SessionJson(leg: "a", tests: [("AddsItem", "passed")]));
        Place("b.json", SessionJson(leg: "b", tests: [("AddsItem", "passed")]));
        TestHistoryFactory history = new(() => new ScriptedHistoryStore(_history.Store(writable: true))
        {
            AppendFailure = (2, HistoryStoreFailure.Timeout),
        });

        RecordRun run = await RecordAsync(Push(_head), Results with { FanIn = true }, history, limits: new RecordLimits(1, AppendLimitsBytes));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        string written = Assert.Single(RunFiles());
        string message = run.Single(DiagnosticCodes.HistoryNotWritten).Message;
        Assert.StartsWith("History not written: the push timed out; 1 of 2 run files are not in history: runs/", message, StringComparison.Ordinal);
        Assert.DoesNotContain(written, message, StringComparison.Ordinal);
        Assert.Single(run.Lines);
    }

    [Fact]
    public async Task TheEnvHintOnlyForThisJobsOwnFile()
    {
        Place("own.json", SessionJson(job: "test", tests: [("AddsItem", "passed")]));
        Place("other.json", SessionJson(job: "lint", tests: [("Lints", "passed")]));
        await RecordAsync(Push(_head), Results with { FanIn = true });

        RecordRun again = await RecordAsync(Push(_head), Results with { FanIn = true });

        Diagnostic[] existing = [.. again.Diagnostics.Where(d => d.Code == DiagnosticCodes.RunAlreadyRecorded)];
        Assert.Equal(2, existing.Length);
        Assert.Single(existing, d => d.Message.EndsWith("Pass --env with the matrix values on each leg.", StringComparison.Ordinal));
    }

    // ---- §4.1: lookups ----

    [Fact]
    public async Task APullRequestMakesNoJobTimesLookup()
    {
        CountingProviderApi api = new();

        await RecordAsync(PullRequest() with { DefaultBranch = null }, api: api);

        Assert.Equal(["DefaultBranch"], api.Calls);
    }

    [Fact]
    public async Task ADefaultBranchRunLooksUpTheJobTimesAfterTheGate()
    {
        CountingProviderApi api = new();

        await RecordAsync(Push(_head) with { JobStartedAt = null }, api: api);

        Assert.Equal(["JobTimes"], api.Calls);
    }

    // ---- §4.5, §4.7: what is recorded ----

    [Fact]
    public async Task AReRunRecordsOnlyItsOwnAttempt()
    {
        Place("attempt2.json", SessionJson(runAttempt: 2, tests: [("AddsItem", "passed")]));
        Place("attempt1.json", SessionJson(runAttempt: 1, tests: [("Removes", "failed")]));

        RecordRun run = await RecordAsync(Push(_head) with { RunAttempt = 2, JobAttempt = "2" });

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        RunFile file = RunFile(Assert.Single(RunFiles()));
        Assert.Equal(["fqn:Shop.Tests.CartTests.AddsItem"], file.Tests.Select(test => test.Key));
        Assert.Equal(2, file.Run.RunAttempt);
    }

    [Fact]
    public async Task NoResultsIsXPD058AndExit0AndOpensNoHistory()
    {
        TestHistoryFactory history = Factory();

        RecordRun run = await RecordAsync(Push(_head), history: history);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal("Nothing recorded: no result files.", run.Single(DiagnosticCodes.NothingRecorded).Message);
        Assert.Equal(0, history.Opens);
    }

    [Fact]
    public async Task OnlySkippedTestsIsXPD058()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "skipped")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            "Nothing recorded: no test in the results has an outcome to record for this run attempt.",
            run.Single(DiagnosticCodes.NothingRecorded).Message);
        Assert.Empty(_history.Paths());
    }

    [Fact]
    public async Task TheProjectionGetsTheContextJob()
    {
        DateTimeOffset runStart = JobStart.AddMinutes(-5);
        Place("session.json", SessionJson(runAttempt: 3, tests: [("AddsItem", "passed")]));
        DateTimeOffset before = DateTimeOffset.UtcNow;

        RecordRun run = await RecordAsync(Push(_head) with { RunAttempt = 3, JobAttempt = "7", RunStartedAt = runStart });

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        RunInfo info = RunFile(Assert.Single(RunFiles())).Run;
        Assert.Equal(3, info.RunAttempt);
        Assert.Equal("7", info.JobAttempt);
        Assert.Equal(JobStart, info.StartedAt);
        Assert.InRange(info.RecordedAt, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));

        // Without a job start, the run start.
        RecordRun second = await RecordAsync(Push(_head) with { RunAttempt = 3, JobAttempt = "8", JobStartedAt = null, RunStartedAt = runStart });
        Assert.Equal(ExitCodes.Success, second.ExitCode);
        Assert.Contains(RunFiles(), path => RunFile(path).Run.JobAttempt == "8" && RunFile(path).Run.StartedAt == runStart);
    }

    // ---- §4.6: stored aliases ----

    [Fact]
    public async Task StoredAliasesAreLeftOut()
    {
        (string from, string to) = Alias();
        StatsState state = new()
        {
            Producer = new HistoryProducer(ProducerInfo.XpingName, "0.0.0"),
            CompactedAt = JobStart.AddDays(-1),
            Window = 100,
            RetainDays = 90,
            PrunedRuns = 0,
            Aliases = [new AliasRecord(from, to, "runs/earlier.json", JobStart.AddDays(-2), AliasStatus.Applied)],
        };
        _history.Seed(
            (HistoryPaths.Meta, Encoding.UTF8.GetString(HistoryJson.Write(Meta()))),
            (HistoryPaths.State, Encoding.UTF8.GetString(HistoryJson.Write(state))));
        Place("session.json", SessionJson(tests: [("fp:cart", "passed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(RunFile(Assert.Single(RunFiles())).Aliases);
    }

    [Fact]
    public async Task AnInvalidStateListsEveryAlias()
    {
        _history.Seed(
            (HistoryPaths.Meta, Encoding.UTF8.GetString(HistoryJson.Write(Meta()))),
            (HistoryPaths.State, "{"));
        Place("session.json", SessionJson(tests: [("fp:cart", "passed")]));

        RecordRun run = await RecordAsync(Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Contains(DiagnosticCodes.HistoryFileInvalid, run.Codes);
        (string from, string to) = Alias();
        Assert.Equal([new RunAlias(from, to)], RunFile(Assert.Single(RunFiles())).Aliases);
    }

    // ---- §6: store failures ----

    [Fact]
    public async Task ATransientPushFailureIsXPD059AndExit0()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        TestHistoryFactory history = new(() => new ScriptedHistoryStore(_history.Store(writable: true))
        {
            AppendFailure = (1, HistoryStoreFailure.PushRetriesExhausted),
        });

        RecordRun run = await RecordAsync(Push(_head), history: history);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            "History not written: 10 pushes lost the race; this run is not in history.",
            run.Single(DiagnosticCodes.HistoryNotWritten).Message);
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task ARejectedTokenIsXPD056AndExit2()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        TestHistoryFactory history = new(() => new ScriptedHistoryStore(_history.Store(writable: true))
        {
            OpenFailure = HistoryStoreFailure.AuthenticationFailed,
        });

        RecordRun run = await RecordAsync(Push(_head), history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "The writer credential was rejected: scripted open failure.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task AProtectedRefIsXPD056AndExit2()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        TestHistoryFactory history = new(() => new ScriptedHistoryStore(_history.Store(writable: true))
        {
            AppendFailure = (1, HistoryStoreFailure.RefProtected),
        });

        RecordRun run = await RecordAsync(Push(_head), history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith(
            "The server refused the push to `xping-history`: scripted append failure.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoHistoryRemoteRefuses()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head), history: new TestHistoryFactory(() => null));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal("History can't be written: the test has no store.", run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    // ---- Results ----

    [Fact]
    public async Task JUnitResultsGetFingerprintKeys()
    {
        // The test folder is known only through the analysis section at HEAD.
        _repo.Commit(
            "tests",
            (".xping.yml", "schemaVersion: \"1.0\"\nanalysis:\n  tests: [\"qa/**\"]\n"),
            ("qa/Cart.cs", """
                namespace Acme.Shop.Tests;

                [TestClass]
                public class CartTests
                {
                    [TestMethod]
                    [TestFingerprint("0b7e3c2a-4d5f-4a6b-8c9d-1e2f3a4b5c6d")]
                    public void AddsAnItem() { }
                }
                """));
        File.Copy(DotNetJUnit, Path.Combine(Directory.CreateDirectory(Path.Combine(_repo.Root, "out")).FullName, "junit.xml"));

        RecordRun run = await RecordAsync(Push(_repo.Head()));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Contains(RunFile(Assert.Single(RunFiles())).Tests, test => test.Key == "fp:0b7e3c2a-4d5f-4a6b-8c9d-1e2f3a4b5c6d");
    }

    [Fact]
    public async Task TheIdentityScanRunsOnlyForJUnitOrTrx()
    {
        _repo.Commit("tests", ("tests/OrderServiceTests.cs", "namespace Sample.Tests;\n\npublic class OrderServiceTests { }\n"));
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        CountingScanner scanner = new();

        await RecordAsync(Push(_head), results: ResultServices.Default with { Scanners = [scanner] });
        Assert.Equal(0, scanner.Scans);

        File.Copy(JUnit, Path.Combine(_repo.Root, "out", "junit.xml"));
        await RecordAsync(Push(_head), results: ResultServices.Default with { Scanners = [scanner] });
        Assert.Equal(1, scanner.Scans);
    }

    // ---- §4.4's base reports ----

    [Fact]
    public async Task GitLabWritesAnEmptyCodeQualityReport()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        string codeQuality = CodeQualityPath();

        RecordRun run = await RecordAsync(Push(_head) with { Provider = SessionCiProvider.GitLab }, summary: new CodeQualityFile(codeQuality));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.DoesNotContain(DiagnosticCodes.SummaryNotWritten, run.Codes);
        Assert.Equal("[]\n", await File.ReadAllTextAsync(codeQuality, Ct));
        Assert.Single(RunFiles());
    }

    [Fact]
    public async Task OnlyGitLabGetsACodeQualityReport()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        string codeQuality = CodeQualityPath();

        RecordRun run = await RecordAsync(Push(_head), summary: new CodeQualityFile(codeQuality));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.False(File.Exists(codeQuality));
    }

    [Fact]
    public async Task ACodeQualityReportIsWrittenEvenWhenImportFails()
    {
        File.Copy(Truncated, Path.Combine(Directory.CreateDirectory(Path.Combine(_repo.Root, "out")).FullName, "truncated.xml"));
        string codeQuality = CodeQualityPath();

        RecordRun run = await RecordAsync(Push(_head) with { Provider = SessionCiProvider.GitLab }, summary: new CodeQualityFile(codeQuality));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.InputUnreadable, run.Codes);
        Assert.Equal("[]\n", await File.ReadAllTextAsync(codeQuality, Ct));
    }

    [Fact]
    public async Task AMissingProjectDirIsXPD051AndKeepsTheExitCode()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(
            Push(_head) with { Provider = SessionCiProvider.GitLab },
            summary: new NoSummaryTarget("CI_PROJECT_DIR", SummaryVariableProblem.Unset));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal("CI summary not written: CI_PROJECT_DIR is not set.", run.Single(DiagnosticCodes.SummaryNotWritten).Message);
        Assert.Single(RunFiles());
    }

    [Fact]
    public async Task AnUnwritableCodeQualityReportIsXPD051AndKeepsTheExitCode()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        // A file where the report's directory should be.
        string blocker = Path.Combine(_repo.Root, "blocker");
        await File.WriteAllTextAsync(blocker, "x", Ct);

        RecordRun run = await RecordAsync(
            Push(_head) with { Provider = SessionCiProvider.GitLab },
            summary: new CodeQualityFile(Path.Combine(blocker, "xping-code-quality.json")));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.StartsWith("CI summary not written to ", run.Single(DiagnosticCodes.SummaryNotWritten).Message, StringComparison.Ordinal);
        Assert.Single(RunFiles());
    }

    [Fact]
    public async Task SarifWritesAnEmptyLog()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        // Relative to the current directory; the missing directory is created.
        RecordRun run = await RecordAsync(Push(_head), Results with { Sarif = "reports/xping.sarif" });

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.DoesNotContain(DiagnosticCodes.SarifBaselineNotWritten, run.Codes);
        string path = Path.Combine(_repo.Root, "reports", "xping.sarif");
        using JsonDocument log = JsonDocument.Parse(await File.ReadAllTextAsync(path, Ct));
        JsonElement sarifRun = Assert.Single(log.RootElement.GetProperty("runs").EnumerateArray());
        Assert.Equal(0, sarifRun.GetProperty("results").GetArrayLength());
        Assert.Equal(ProducerInfo.XpingName, sarifRun.GetProperty("tool").GetProperty("driver").GetProperty("name").GetString());
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Fact]
    public async Task AnUnwritableSarifIsXPD052AndKeepsTheExitCode()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));
        await File.WriteAllTextAsync(Path.Combine(_repo.Root, "blocker"), "x", Ct);

        RecordRun run = await RecordAsync(Push(_head), Results with { Sarif = "blocker/xping.sarif" });

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.StartsWith(
            "SARIF baseline not written to blocker/xping.sarif: ", run.Single(DiagnosticCodes.SarifBaselineNotWritten).Message, StringComparison.Ordinal);
        Assert.Single(RunFiles());
    }

    [Fact]
    public async Task MalformedJUnitExits2()
    {
        File.Copy(Truncated, Path.Combine(Directory.CreateDirectory(Path.Combine(_repo.Root, "out")).FullName, "truncated.xml"));
        TestHistoryFactory history = Factory();

        RecordRun run = await RecordAsync(Push(_head), history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.InputUnreadable, run.Codes);
        Assert.Equal(0, history.Opens);
    }

    [Fact]
    public async Task AnUnexpectedExceptionExits70()
    {
        Place("session.json", SessionJson(tests: [("AddsItem", "passed")]));

        RecordRun run = await RecordAsync(Push(_head), history: new TestHistoryFactory(() => throw new InvalidOperationException("store broke")));

        Assert.Equal(ExitCodes.InternalError, run.ExitCode);
        Assert.Equal("System.InvalidOperationException: store broke", run.Single(DiagnosticCodes.InternalError).Message);
    }

    [Fact]
    public async Task TheRunFileHoldsNoSensitiveField()
    {
        File.Copy(FullSession, Path.Combine(Directory.CreateDirectory(Path.Combine(_repo.Root, "out")).FullName, "full.json"));

        RecordRun run = await RecordAsync(Push(_head) with { RunAttempt = 2 }, Results with { FanIn = true });

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        string text = _history.Show(Assert.Single(RunFiles()));
        Assert.DoesNotContain("GitHub Actions 17", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Values differ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/home/runner", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Database not ready", text, StringComparison.Ordinal);
    }

    private const long AppendLimitsBytes = Xping.History.Stores.AppendLimits.MaxBytes;

    // $CI_PROJECT_DIR/xping-code-quality.json, the GitLab adapter's target.
    private string CodeQualityPath() => Path.Combine(_repo.Root, "xping-code-quality.json");

    private ProviderContext PullRequest() => Push(_head) with
    {
        Event = RunEvent.PullRequest,
        Branch = "feature",
        PullRequest = new PullRequestRef { Number = 7, BaseBranch = "main", HeadBranch = "feature", HeadSha = _head, IsFork = false },
    };

    private static HistoryMeta Meta() => new() { CreatedAt = JobStart.AddDays(-10), Producer = new HistoryProducer(ProducerInfo.XpingName, "0.0.0") };

    // What the "fp:cart" execution of the harness implies (Spec 002 §8).
    private static (string From, string To) Alias() =>
        (IdentityKeys.ForRunName(IdentityKeys.RunName("Shop.Tests.CartTests.Fingerprinted", null), null), "fp:cart");

    private sealed class CountingScanner : IIdentityScanner
    {
        private readonly CSharpIdentityScanner _inner = new();

        public int Scans { get; private set; }

        public IReadOnlyList<string> Languages => _inner.Languages;

        public IdentityScan Scan(IReadOnlyList<SourceFile> files, CancellationToken cancellationToken)
        {
            Scans++;
            return _inner.Scan(files, cancellationToken);
        }
    }
}
