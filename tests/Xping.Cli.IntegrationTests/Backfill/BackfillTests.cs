// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Cli.Backfill;
using Xping.Cli.IntegrationTests.Check;
using Xping.Cli.IntegrationTests.Compact;
using Xping.Cli.IntegrationTests.Record;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Fold;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.Providers;
using Xping.Providers.Backfill;
using Xping.Session.Models.Environments;
using Xping.Testing;

using static Xping.Cli.IntegrationTests.Backfill.BackfillHarness;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Backfill;

/// <summary><c>xping backfill</c> end to end (Spec 052 §12.2), over a history branch in a local bare repository.</summary>
public sealed class BackfillTests : IDisposable
{
    private readonly TempGitRepo _repo;
    private readonly HistoryBranch _history;
    private readonly string _head;

    public BackfillTests()
    {
        _repo = TempGitRepo.Init();
        _head = _repo.Commit("init", ("README.md", "# shop\n"));
        _history = HistoryBranch.Create();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _repo.Dispose();
        _history.Dispose();
    }

    private TestHistoryFactory Factory() => new(() => _history.Store(writable: true));

    private Task<BackfillRunResult> BackfillAsync(
        FakeBackfillSource source,
        BackfillOptions? options = null,
        ProviderContext? context = null,
        TestHistoryFactory? history = null,
        BackfillLimits? limits = null,
        CancellationToken? cancellationToken = null) =>
        RunAsync(_repo.Root, context ?? Manual(_head), options ?? Options(), history ?? Factory(), source.Result(), limits, cancellationToken ?? Ct);

    private string[] RunFiles() => RunFiles(_history);

    private static string[] RunFiles(HistoryBranch history) =>
        [.. history.Paths().Where(path => path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))];

    private RunFile RunFile(string path) =>
        HistoryJson.ReadRun(Encoding.UTF8.GetBytes(_history.Show(path)), path).Value
        ?? throw new InvalidOperationException("Not a run file: " + path);

    private RunFile SingleRunFile() => RunFile(Assert.Single(RunFiles()));

    private static HistoryMeta Meta() => new() { CreatedAt = Day0, Producer = new HistoryProducer(ProducerInfo.XpingName, "0.0.0") };

    // A run file of fixture run n as record would write it: another key and job attempt than backfill's.
    private Task SeedRecordedAsync(int n, string jobAttempt = "7", SessionCiProvider provider = SessionCiProvider.GitHub) =>
        _history.AppendAsync(
        [
            new RunFile
            {
                Producer = new HistoryProducer(ProducerInfo.XpingName, "0.0.0"),
                Run = new RunInfo
                {
                    Provider = provider,
                    Repository = "acme/shop",
                    RunId = RunId(n),
                    JobAttempt = jobAttempt,
                    CommitSha = Sha(n),
                    Branch = "main",
                    StartedAt = Day0.AddHours(n),
                    RecordedAt = Day0.AddHours(n).AddMinutes(5),
                },
                Environment = new SessionEnvironment { Key = "linux-x64/fanin", KeySource = EnvironmentKeySource.Override },
                Tests = [HistoryBranch.Pass("fqn:Shop.Tests.CartTests.AddsItem", 10)],
            },
        ],
        Ct);

    // ---- Breakdown acceptance ----

    [Fact]
    public async Task AHundredRunsGiveAHundredRunFiles()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(100);

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(100, RunFiles().Length);
        Assert.Equal(100, RunFiles().Select(path => BackfillRuns.InHistory([path]).Single()).Distinct().Count());
        Assert.Equal("Backfill done: 100 runs added.", run.Summary);
    }

    [Fact]
    public async Task ASecondBackfillAddsNothingAndFetchesNothing()
    {
        await BackfillAsync(new FakeBackfillSource().AddRuns(100));
        string[] before = RunFiles();
        FakeBackfillSource again = new FakeBackfillSource().AddRuns(100);

        BackfillRunResult run = await BackfillAsync(again);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(0, again.Fetches);
        Assert.Empty(again.JobListings);
        Assert.Equal(before, RunFiles());
        Assert.Equal("Backfill done: 0 runs added, 100 already in history.", run.Summary);
    }

    [Fact]
    public async Task AnInterruptedBackfillResumes()
    {
        FakeBackfillSource first = new FakeBackfillSource().AddRuns(100);
        first.ListJobsFailure = call => call == 60
            ? new BackfillSourceException(BackfillSourceFailure.RateLimited, "rate limited", Now.AddHours(1))
            : null;

        BackfillRunResult stopped = await BackfillAsync(first, limits: new BackfillLimits(25));

        Assert.Equal(ExitCodes.Success, stopped.ExitCode);
        Assert.Equal(59, RunFiles().Length);
        Assert.Equal(
            "Backfill stopped: GitHub rate limit until 2026-12-01T13:00:00Z; run xping backfill again to continue.",
            stopped.Single(DiagnosticCodes.BackfillStopped).Message);
        Assert.Equal("Backfill stopped (XPD081): 59 runs added; run xping backfill again to continue.", stopped.Summary);

        BackfillRunResult resumed = await BackfillAsync(new FakeBackfillSource().AddRuns(100), limits: new BackfillLimits(25));

        Assert.Equal(ExitCodes.Success, resumed.ExitCode);
        Assert.Equal("Backfill done: 41 runs added, 59 already in history.", resumed.Summary);
        Assert.Equal(100, RunFiles().Length);
        Assert.Equal(100, RunFiles().Select(path => BackfillRuns.InHistory([path]).Single()).Distinct().Count());
    }

    // ---- Idempotence ----

    [Fact]
    public async Task ARunRecordedByRecordIsSkipped()
    {
        await SeedRecordedAsync(1);
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(1);

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(RunFiles());
        Assert.Equal(0, source.Fetches);
        Assert.Equal("Backfill done: 0 runs added, 1 already in history.", run.Summary);
    }

    [Fact]
    public async Task AFanInRunIsNotDoubled()
    {
        // GitLab: record --fan-in names the fan-in job's id; backfill names each test job's (Spec 040 §7.1).
        await SeedRecordedAsync(1, jobAttempt: "9999", SessionCiProvider.GitLab);
        FakeBackfillSource source = new FakeBackfillSource(SessionCiProvider.GitLab).Add(
            Run(1, SessionCiProvider.GitLab),
            FakeJob.WithJUnit(Job("unit", runAttempt: null, jobAttempt: "501")),
            FakeJob.WithJUnit(Job("integration", runAttempt: null, jobAttempt: "502")));

        BackfillRunResult run = await BackfillAsync(source, context: Manual(_head, SessionCiProvider.GitLab));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(RunFiles());
        Assert.Equal(0, source.Fetches);
    }

    [Fact]
    public async Task RunsBeforePrunedBeforeAreNotListed()
    {
        await SeedRecordedAsync(1);
        await CompactHarness.FoldAsync(_history, Now, retainDays: 30, Ct);
        DateTimeOffset prunedBefore = CompactHarness.State(_history).PrunedBefore!.Value;
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(3);

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(prunedBefore, Assert.Single(source.Queries).Since);
        Assert.True(prunedBefore > Now.AddDays(-90));
        Assert.Empty(RunFiles());
    }

    [Fact]
    public async Task TheLast24HoursAreLeftToRecord()
    {
        FakeBackfillSource source = new FakeBackfillSource()
            .Add(Run(1) with { RunStartedAt = Now.AddHours(-24) }, FakeJob.WithJUnit(Job()))
            .Add(Run(2) with { RunStartedAt = Now.AddHours(-5) }, FakeJob.WithJUnit(Job()));

        BackfillRunResult run = await BackfillAsync(source);

        // The settle time (6 h) is left to record; a day-old run is imported.
        Assert.Equal(Now - HistoryCompaction.SettleTime, Assert.Single(source.Queries).Until);
        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(RunId(1), SingleRunFile().Run.RunId);
    }

    // ---- Whole runs ----

    [Fact]
    public async Task AFailedFetchSkipsTheWholeRun()
    {
        FakeBackfillSource failing = new FakeBackfillSource().Add(
            Run(1), FakeJob.WithJUnit(Job("unit")), new FakeJob(Job("integration"), BackfillFetchState.Failed));

        BackfillRunResult run = await BackfillAsync(failing);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(RunFiles());
        Assert.Equal(
            "1 run not backfilled (1 fetch failed): `1001` (fetch failed). The next backfill tries them again; --verbose says why.",
            run.Single(DiagnosticCodes.RunsNotBackfilled).Message);
        Assert.Equal("Backfill done: 0 runs added, 1 not imported (XPD080).", run.Summary);

        BackfillRunResult next = await BackfillAsync(new FakeBackfillSource().Add(
            Run(1), FakeJob.WithJUnit(Job("unit")), FakeJob.WithJUnit(Job("integration"))));

        Assert.Equal("Backfill done: 1 run added.", next.Summary);
        Assert.Equal(2, RunFiles().Length);
    }

    [Fact]
    public async Task ABrokenReportSkipsTheWholeRun()
    {
        FakeBackfillSource source = new FakeBackfillSource().Add(
            Run(1),
            FakeJob.WithJUnit(Job("unit")),
            new FakeJob(Job("integration"), BackfillFetchState.Fetched, ("results.xml", JUnit), ("broken.xml", Truncated)));

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(RunFiles());
        Assert.Contains("(import failed)", run.Single(DiagnosticCodes.RunsNotBackfilled).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADamagedCaptureGroupSkipsTheWholeRun()
    {
        FakeBackfillSource source = new FakeBackfillSource().Add(
            Run(1),
            FakeJob.WithJUnit(Job("unit")),
            new FakeJob(Job("integration"), BackfillFetchState.Fetched, ("summary.json", """{"schemaVersion":"2.0","captureId":"x"}""")));

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Empty(RunFiles());
        Assert.Contains("(import failed)", run.Single(DiagnosticCodes.RunsNotBackfilled).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AJobWithoutResultsLeavesTheRestOfTheRun()
    {
        FakeBackfillSource source = new FakeBackfillSource().Add(
            Run(1), new FakeJob(Job("lint"), BackfillFetchState.NoResults), FakeJob.WithJUnit(Job("unit")));

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal("unit", SingleRunFile().Environment.Job?.Name);
        Assert.Equal("Backfill done: 1 run added.", run.Summary);
    }

    [Fact]
    public async Task AnExpiredJobLeavesTheRestOfTheRun()
    {
        FakeBackfillSource source = new FakeBackfillSource().Add(
            Run(1), new FakeJob(Job("old"), BackfillFetchState.Expired), FakeJob.WithJUnit(Job("unit")));

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal("unit", SingleRunFile().Environment.Job?.Name);
        Assert.Equal("Backfill done: 1 run added.", run.Summary);
    }

    [Fact]
    public async Task ARunWhoseResultsExpiredIsCountedExpired()
    {
        FakeBackfillSource source = new FakeBackfillSource()
            .Add(Run(1), new FakeJob(Job("unit"), BackfillFetchState.Expired), new FakeJob(Job("lint"), BackfillFetchState.NoResults))
            .Add(Run(2), new FakeJob(Job("lint"), BackfillFetchState.NoResults));

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(RunFiles());
        Assert.Equal("Backfill done: 0 runs added, 1 without results, 1 expired.", run.Summary);
    }

    [Fact]
    public async Task ARunsFilesAreOneCommit()
    {
        await BackfillAsync(new FakeBackfillSource().AddRuns(1));
        int before = _history.Commits();

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(1).Add(
            Run(2), FakeJob.WithJUnit(Job("unit")), FakeJob.WithJUnit(Job("integration")), FakeJob.WithJUnit(Job("e2e"))));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(before + 1, _history.Commits());
        Assert.Equal(4, RunFiles().Length);
        Assert.Contains("Added 1 run (3 run files) started 2026-10-01 to 2026-10-01.", run.Lines);
    }

    // ---- Content ----

    [Fact]
    public async Task FilesAreMarkedBackfilled()
    {
        await BackfillAsync(new FakeBackfillSource().AddRuns(1));

        RunFile file = SingleRunFile();
        Assert.True(file.Backfilled);
        Assert.Equal(Now, file.Run.RecordedAt);
        Assert.Contains("\"backfilled\":true", _history.Show(Assert.Single(RunFiles())), StringComparison.Ordinal);
    }

    [Fact]
    public async Task JobAttemptAndStartComeFromTheJob()
    {
        DateTimeOffset jobStart = Day0.AddHours(1).AddMinutes(3);
        await BackfillAsync(new FakeBackfillSource().Add(Run(1), FakeJob.WithJUnit(Job(runAttempt: 2, jobAttempt: "2", startedAt: jobStart))));

        RunFile file = SingleRunFile();
        Assert.Equal("2", file.Run.JobAttempt);
        Assert.Equal(2, file.Run.RunAttempt);
        Assert.Equal(jobStart, file.Run.StartedAt);
        Assert.Equal(RunId(1), file.Run.RunId);
        Assert.Equal(Sha(1), file.Run.CommitSha);
    }

    [Fact]
    public async Task EachAttemptOfARunGetsItsOwnFile()
    {
        await BackfillAsync(new FakeBackfillSource().Add(
            Run(1), FakeJob.WithJUnit(Job(runAttempt: 1, jobAttempt: "1")), FakeJob.WithJUnit(Job(runAttempt: 2, jobAttempt: "2"))));

        RunFile[] files = [.. RunFiles().Select(RunFile)];
        Assert.Equal([1, 2], files.Select(file => file.Run.RunAttempt).Order());
        Assert.Equal(["1", "2"], files.Select(file => file.Run.JobAttempt).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task SessionFilesKeepTheirOwnKey()
    {
        string session = RecordHarness.SessionJson(job: "sdk", runId: RunId(1), tests: [("AddsItem", "passed")]);

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().Add(
            Run(1), new FakeJob(Job("unit", exact: false), BackfillFetchState.Fetched, ("session.json", session))));

        RunFile file = SingleRunFile();
        Assert.Equal("linux-x64/sdk", file.Environment.Key);
        Assert.Equal("sdk", file.Environment.Job?.Name);

        // The writer ran in the job, so the key is exact whatever the source could rebuild.
        Assert.DoesNotContain(DiagnosticCodes.BackfillKeyApproximate, run.Codes);
    }

    [Fact]
    public async Task JUnitGetsTheJobsKeyAndFqnKeys()
    {
        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(1));

        RunFile file = SingleRunFile();
        Assert.Equal("linux-x64/job:test", file.Environment.Key);
        Assert.Equal(3 - 1, file.Tests.Count);
        Assert.All(file.Tests, test => Assert.StartsWith("fqn:", test.Key, StringComparison.Ordinal));
        Assert.DoesNotContain(DiagnosticCodes.BackfillKeyApproximate, run.Codes);
    }

    [Fact]
    public async Task AnApproximateKeyIsXPD083()
    {
        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource()
            .Add(Run(1), FakeJob.WithJUnit(Job(exact: false)))
            .Add(Run(2), FakeJob.WithJUnit(Job(exact: false)))
            .Add(Run(3), FakeJob.WithJUnit(Job())));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(3, RunFiles().Length);
        Assert.Equal(
            "2 run files have an environment key the provider's API couldn't fully rebuild; "
            + "their baselines may not match runs recorded by record (Spec 052 §6).",
            run.Single(DiagnosticCodes.BackfillKeyApproximate).Message);
    }

    [Fact]
    public async Task TwoJobsWithOnePathKeepTheFirst()
    {
        string other = JUnit.Replace("RejectsEmptyOrder", "RejectsNullOrder", StringComparison.Ordinal);

        await BackfillAsync(new FakeBackfillSource().Add(
            Run(1),
            FakeJob.WithJUnit(Job()),
            new FakeJob(Job() with { SourceId = "leg-2" }, BackfillFetchState.Fetched, ("results.xml", other))));

        RunFile file = SingleRunFile();
        Assert.Contains(file.Tests, test => test.Key.EndsWith("RejectsEmptyOrder", StringComparison.Ordinal));
        Assert.DoesNotContain(file.Tests, test => test.Key.EndsWith("RejectsNullOrder", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSameDataGivesTheSameBytes()
    {
        using HistoryBranch second = HistoryBranch.Create();
        static FakeBackfillSource Data() => new FakeBackfillSource().AddRuns(3).Add(
            Run(4),
            FakeJob.WithJUnit(Job("unit")),
            new FakeJob(Job("sdk"), BackfillFetchState.Fetched, ("s.json", RecordHarness.SessionJson(job: "sdk", runId: RunId(4), tests: [("AddsItem", "failed")]))));

        await BackfillAsync(Data());
        await BackfillAsync(Data(), history: new TestHistoryFactory(() => second.Store(writable: true)));

        string[] paths = RunFiles();
        Assert.Equal(5, paths.Length);
        Assert.Equal(paths, RunFiles(second));
        Assert.All(paths, path => Assert.Equal(_history.Show(path), second.Show(path)));
    }

    [Fact]
    public async Task TheRunFileHoldsNoSensitiveField()
    {
        BackfillJob job = Job() with
        {
            Runner = RunnerFacts.Unknown with { Os = RunnerOs.Linux, Arch = RunnerArch.X64, Name = "runner-secret-name-7" },
        };

        await BackfillAsync(new FakeBackfillSource().Add(Run(1), FakeJob.WithJUnit(job)));

        string text = _history.Show(Assert.Single(RunFiles()));
        Assert.DoesNotContain("runner-secret-name-7", text, StringComparison.Ordinal);
        Assert.DoesNotContain(JobToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain(WriterToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert.Equal() Failure", text, StringComparison.Ordinal);
        Assert.DoesNotContain("runner-1", text, StringComparison.Ordinal);
    }

    // ---- Range and budget ----

    [Fact]
    public async Task MaxRunsCountsOnlyAddedRuns()
    {
        await SeedRecordedAsync(1);
        FakeBackfillSource source = new FakeBackfillSource()
            .AddRuns(1)
            .Add(Run(2), new FakeJob(Job(), BackfillFetchState.NoResults))
            .AddRuns(3, first: 3);

        BackfillRunResult run = await BackfillAsync(source, Options(maxRuns: 2));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(3, RunFiles().Length);
        Assert.Equal(
            "Backfill stopped (--max-runs 2 reached): 2 runs added, 1 already in history, 1 without results; run xping backfill again to continue.",
            run.Summary);
        Assert.DoesNotContain(source.JobListings, listed => listed.Run.RunId == RunId(5));
    }

    [Fact]
    public async Task TheWalkIsOldestFirst()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(5);

        await BackfillAsync(source);

        Assert.Equal([RunId(1), RunId(2), RunId(3), RunId(4), RunId(5)], source.JobListings.Select(run => run.Run.RunId));
    }

    [Fact]
    public async Task ARunWithoutAnyStartTimeIsInvalid()
    {
        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().Add(Run(1) with { RunStartedAt = null }, FakeJob.WithJUnit(Job())));

        Assert.Empty(RunFiles());
        Assert.Contains("`1001` (invalid)", run.Single(DiagnosticCodes.RunsNotBackfilled).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABadJobAttemptSkipsTheWholeRun()
    {
        FakeBackfillSource source = new FakeBackfillSource().Add(Run(1), FakeJob.WithJUnit(Job("unit")), FakeJob.WithJUnit(Job("e2e", jobAttempt: "1a")));

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Empty(RunFiles());
        Assert.Equal(0, source.Fetches);
        Assert.Contains("(1 invalid)", run.Single(DiagnosticCodes.RunsNotBackfilled).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunRecordedDuringTheBackfillIsDropped()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(2);
        bool landed = false;
        source.BeforeFetch = async _ =>
        {
            // Run 1 is pending in the batch when record writes it.
            if (source.Fetches == 2 && !landed)
            {
                landed = true;
                await SeedRecordedAsync(1);
            }
        };

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(2, RunFiles().Length);
        Assert.Equal("Backfill done: 1 run added, 1 already in history.", run.Summary);
        Assert.Single(RunFiles(), path => BackfillRuns.InHistory([path]).Single().RunId == RunId(1));
    }

    [Fact]
    public async Task APersistentRateLimitStopsTheWalk()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(3);
        source.ListJobsFailure = _ => new BackfillSourceException(BackfillSourceFailure.RateLimited, "rate limited");

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(source.JobListings);
        Assert.Empty(RunFiles());
        Assert.Equal("Backfill stopped: GitHub rate limit; run xping backfill again to continue.", run.Single(DiagnosticCodes.BackfillStopped).Message);
    }

    [Fact]
    public async Task AnUnreachableProviderStopsTheWalk()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(3);
        source.ListJobsFailure = call => call == 2 ? new BackfillSourceException(BackfillSourceFailure.Unreachable, "HTTP 502.") : null;

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(RunFiles());
        Assert.Equal(
            "Backfill stopped: GitHub can't be reached (HTTP 502); run xping backfill again to continue.",
            run.Single(DiagnosticCodes.BackfillStopped).Message);
    }

    [Fact]
    public async Task SinceDefaultsToRetainDays()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(1);
        await BackfillAsync(source);
        Assert.Equal(Now.AddDays(-90), Assert.Single(source.Queries).Since);

        _repo.Commit("config", (".xping.yml", "schemaVersion: \"1.0\"\nhistory:\n  retainDays: 30\n"));
        FakeBackfillSource configured = new FakeBackfillSource().AddRuns(1);
        await BackfillAsync(configured, context: Manual(_repo.Head()));
        Assert.Equal(Now.AddDays(-30), Assert.Single(configured.Queries).Since);

        DateTimeOffset since = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        FakeBackfillSource given = new FakeBackfillSource().AddRuns(1);
        await BackfillAsync(given, Options(since: since));
        Assert.Equal(since, Assert.Single(given.Queries).Since);
    }

    [Fact]
    public async Task NothingInRangeIsExit0()
    {
        FakeBackfillSource none = new();
        BackfillRunResult empty = await BackfillAsync(none);

        Assert.Equal(ExitCodes.Success, empty.ExitCode);
        Assert.Equal(
            ["Nothing to backfill: the provider lists no default-branch run between 2026-09-02T12:00:00Z and 2026-12-01T06:00:00Z."],
            empty.Lines);

        FakeBackfillSource later = new FakeBackfillSource().AddRuns(1);
        BackfillRunResult noTime = await BackfillAsync(later, Options(since: Now.AddHours(-1)));

        Assert.Equal(ExitCodes.Success, noTime.ExitCode);
        Assert.Equal(["Nothing to backfill: no time between 2026-12-01T11:00:00Z and 2026-12-01T06:00:00Z."], noTime.Lines);
        Assert.Empty(later.Queries);
        Assert.Empty(RunFiles());
    }

    // ---- Batches ----

    [Fact]
    public async Task ABatchHoldsAHundredRuns()
    {
        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(101));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            [
                "Added 100 runs (100 run files) started 2026-10-01 to 2026-10-05.",
                "Added 1 run (1 run file) started 2026-10-05 to 2026-10-05.",
                "Backfill done: 101 runs added.",
            ],
            run.Lines);
    }

    [Fact]
    public async Task ABatchSplitsBeforeTheStoreLimit()
    {
        FakeBackfillSource source = new();
        for (int n = 1; n <= 3; n++)
            source.Add(Run(n), FakeJob.WithJUnit(Job("unit")), FakeJob.WithJUnit(Job("e2e")));

        BackfillRunResult run = await BackfillAsync(source, limits: new BackfillLimits(MaxFiles: 3));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(3, run.Lines.Count(line => line.StartsWith("Added 1 run (2 run files)", StringComparison.Ordinal)));
        Assert.Equal(6, RunFiles().Length);
    }

    [Fact]
    public async Task ARunOverTheLimitIsXPD080()
    {
        FakeBackfillSource source = new FakeBackfillSource()
            .Add(Run(1), FakeJob.WithJUnit(Job("unit")), FakeJob.WithJUnit(Job("e2e")))
            .AddRuns(1, first: 2);

        BackfillRunResult run = await BackfillAsync(source, limits: new BackfillLimits(MaxFiles: 1));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(RunId(2), SingleRunFile().Run.RunId);
        Assert.Contains("`1001` (too large)", run.Single(DiagnosticCodes.RunsNotBackfilled).Message, StringComparison.Ordinal);
    }

    // ---- Refusals ----

    [Fact]
    public async Task APullRequestRefusesWithXPD056()
    {
        ProviderContext pullRequest = Manual(_head) with
        {
            Event = RunEvent.PullRequest,
            Branch = "feature",
            PullRequest = new PullRequestRef { Number = 7, BaseBranch = "main", HeadBranch = "feature" },
        };
        TestHistoryFactory history = Factory();

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(1), context: pullRequest, history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "History is written only from default-branch runs; this is a pullRequest run.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Empty(run.Adapter.BackfillRequests);
        Assert.Equal(0, history.Opens);
    }

    [Fact]
    public async Task NoWriterTokenRefuses()
    {
        BackfillRunResult run = await BackfillAsync(
            new FakeBackfillSource().AddRuns(1), context: Manual(_head) with { Tokens = new TokenPresence(Api: true, HistoryWriter: false) });

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith("XPING_HISTORY_TOKEN is not set.", run.Single(DiagnosticCodes.HistoryWriteRefused).Message, StringComparison.Ordinal);
        Assert.Empty(run.Adapter.BackfillRequests);
    }

    [Fact]
    public async Task NoContextRefuses()
    {
        BackfillRunResult run = await RunAsync(_repo.Root, null, Options(), Factory(), BackfillSourceResult.NotBuilt, cancellationToken: Ct);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal("backfill runs only in CI: no CI provider detected.", run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task AnUnexpectedFailureIsAnInternalError()
    {
        TestHistoryFactory history = new(() => throw new InvalidOperationException("the store broke"));

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(1), history: history);

        Assert.Equal(ExitCodes.InternalError, run.ExitCode);
        Assert.Equal("System.InvalidOperationException: the store broke", run.Single(DiagnosticCodes.InternalError).Message);
    }

    [Fact]
    public async Task NoSourceIsXPD079()
    {
        TestHistoryFactory history = Factory();
        BackfillRunResult run = await RunAsync(_repo.Root, Manual(_head), Options(), history, BackfillSourceResult.NotBuilt, cancellationToken: Ct);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal("backfill isn't available for GitHub yet.", run.Single(DiagnosticCodes.BackfillUnavailable).Message);
        Assert.Equal(0, history.Opens);
    }

    [Fact]
    public async Task NoProviderTokenIsXPD079()
    {
        BackfillRunResult run = await RunAsync(
            _repo.Root, Manual(_head), Options(), Factory(), BackfillSourceResult.Unavailable(BackfillUnavailableReason.NoToken), cancellationToken: Ct);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "backfill reads past runs with GITHUB_TOKEN, which is not set: map `GITHUB_TOKEN` into the backfill step with `actions: read` and `contents: read`.",
            run.Single(DiagnosticCodes.BackfillUnavailable).Message);
    }

    [Fact]
    public async Task AnOptionForAnotherProviderIsXPD079()
    {
        BackfillRunResult run = await RunAsync(
            _repo.Root,
            Manual(_head, SessionCiProvider.GitLab),
            Options(sourceOptions: new BackfillSourceOptions([new BackfillArtifactRule("results", null, null, null)], [])),
            Factory(),
            BackfillSourceResult.Unavailable(BackfillUnavailableReason.OptionNotSupported),
            cancellationToken: Ct);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal("backfill option --artifact applies to GitHub only.", run.Single(DiagnosticCodes.BackfillUnavailable).Message);
    }

    [Fact]
    public async Task ADeniedTokenFlushesThenExits2()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(3);
        source.ListJobsFailure = call => call == 3 ? new BackfillSourceException(BackfillSourceFailure.Denied, "HTTP 403.") : null;

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(2, RunFiles().Length);
        Assert.Equal(
            "backfill can't read past runs: GitHub refused the token (HTTP 403); map `GITHUB_TOKEN` into the backfill step with `actions: read` and `contents: read`.",
            run.Single(DiagnosticCodes.BackfillUnavailable).Message);
        Assert.Equal("Backfill stopped (XPD079): 2 runs added; run xping backfill again to continue.", run.Summary);
    }

    [Fact]
    public async Task ANewerHistoryRefuses()
    {
        string meta = Encoding.UTF8.GetString(HistoryJson.Write(Meta())).Replace("\"1.0\"", "\"2.0\"", StringComparison.Ordinal);
        _history.Seed((HistoryPaths.Meta, meta));
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(1);

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.HistoryVersionUnsupported, run.Codes);
        Assert.Equal(
            "History on `xping-history` was written by a newer Xping; upgrade to backfill.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Empty(source.Queries);
    }

    [Fact]
    public async Task AnInvalidStateRefuses()
    {
        _history.Seed(
            (HistoryPaths.Meta, Encoding.UTF8.GetString(HistoryJson.Write(Meta()))),
            (HistoryPaths.State, "{"));
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(1);

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.HistoryFileInvalid, run.Codes);
        Assert.Equal(
            "History on `xping-history` has an invalid stats/state.json; backfill writes nothing into it.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Empty(source.Queries);
    }

    [Fact]
    public async Task ABranchThatIsntHistoryRefuses()
    {
        _history.Seed(("README.md", "not history\n"));

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(1));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "Branch `xping-history` exists and isn't Xping history (no meta.json); backfill never writes into it.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task AJobStartedInTheSettleTimeSkipsTheRun()
    {
        FakeBackfillSource source = new FakeBackfillSource()
            .Add(Run(1), FakeJob.WithJUnit(Job(startedAt: Now.AddHours(-1))))
            .AddRuns(1, first: 2);

        BackfillRunResult run = await BackfillAsync(source);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(RunId(2), SingleRunFile().Run.RunId);
        Assert.DoesNotContain(DiagnosticCodes.RunsNotBackfilled, run.Codes);
        Assert.Equal("Backfill done: 1 run added, 1 in settle time.", run.Summary);
    }

    [Fact]
    public async Task AnAttemptStartedInTheSettleTimeSkipsTheRun()
    {
        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().Add(
            Run(1), FakeJob.WithJUnit(Job(runAttempt: 2, jobAttempt: "2") with { AttemptStartedAt = Now.AddHours(-2) })));

        Assert.Empty(RunFiles());
        Assert.Equal("Backfill done: 0 runs added, 1 in settle time.", run.Summary);
    }

    [Fact]
    public async Task AnAttemptStartBeforeSinceIsInvalid()
    {
        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().Add(
            Run(1), FakeJob.WithJUnit(Job() with { AttemptStartedAt = Now.AddDays(-100) })));

        Assert.Empty(RunFiles());
        Assert.Contains("(1 invalid)", run.Single(DiagnosticCodes.RunsNotBackfilled).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheAttemptStartIsTheRunFilesStart()
    {
        DateTimeOffset attempt = Day0.AddDays(2);

        await BackfillAsync(new FakeBackfillSource().Add(
            Run(1), FakeJob.WithJUnit(Job(runAttempt: 2, jobAttempt: "2") with { AttemptStartedAt = attempt })));

        Assert.Equal(attempt, SingleRunFile().Run.StartedAt);
    }

    [Fact]
    public async Task SourceOptionsReachTheSource()
    {
        BackfillSourceOptions given = new([new BackfillArtifactRule("junit", "ci.yml", "test", "net8")], ["ci.yml"]);

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(1), Options(sourceOptions: given));

        Assert.Same(given, Assert.Single(run.Adapter.BackfillRequests));
    }

    [Fact]
    public async Task ARejectedPushIsXPD056AndExit2()
    {
        var history = new TestHistoryFactory(() => new ScriptedHistoryStore(_history.Store(writable: true))
        {
            AppendFailure = (1, HistoryStoreFailure.AuthenticationFailed),
        });

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(2), history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith("The writer credential was rejected", run.Single(DiagnosticCodes.HistoryWriteRefused).Message, StringComparison.Ordinal);
        Assert.Empty(RunFiles());
    }

    [Fact]
    public async Task ATransientPushFailureIsXPD081AndExit0()
    {
        var history = new TestHistoryFactory(() => new ScriptedHistoryStore(_history.Store(writable: true))
        {
            AppendFailure = (2, HistoryStoreFailure.PushRetriesExhausted),
        });

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(3), history: history, limits: new BackfillLimits(1));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(RunFiles());
        Assert.Equal(
            "Backfill stopped: 10 pushes lost the race; run xping backfill again to continue.",
            run.Single(DiagnosticCodes.BackfillStopped).Message);
        Assert.Equal("Backfill stopped (XPD081): 1 run added; run xping backfill again to continue.", run.Summary);
    }

    [Fact]
    public async Task ADeniedTokenStillExits2WhenTheFlushIsLost()
    {
        var history = new TestHistoryFactory(() => new ScriptedHistoryStore(_history.Store(writable: true))
        {
            AppendFailure = (1, HistoryStoreFailure.PushRetriesExhausted),
        });
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(3);
        source.ListJobsFailure = call => call == 3 ? new BackfillSourceException(BackfillSourceFailure.Denied, "HTTP 403.") : null;

        BackfillRunResult run = await BackfillAsync(source, history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Empty(RunFiles());
        Assert.Contains(DiagnosticCodes.BackfillStopped, run.Codes);
        Assert.Contains(DiagnosticCodes.BackfillUnavailable, run.Codes);
        Assert.StartsWith("Backfill stopped (XPD079)", run.Summary, StringComparison.Ordinal);
    }

    // ---- The rest ----

    [Fact]
    public async Task ACompactedHistoryIsXPD082()
    {
        await SeedRecordedAsync(1);
        await CompactHarness.FoldAsync(_history, Now, retainDays: 90, Ct);

        BackfillRunResult run = await BackfillAsync(new FakeBackfillSource().AddRuns(1, first: 2));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(DiagnosticSeverity.Info, run.Single(DiagnosticCodes.BackfillIntoCompactedHistory).Severity);
        Assert.Equal("Backfill done: 1 run added.", run.Summary);
    }

    [Fact]
    public async Task DryRunWritesNothing()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(3);

        BackfillRunResult run = await BackfillAsync(source, Options(dryRun: true));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            [
                "Would add 3 runs (3 run files) started 2026-10-01 to 2026-10-01.",
                "Backfill done: 3 runs would be added.",
                "Dry run: nothing written.",
            ],
            run.Lines);
        Assert.Equal(3, source.Fetches);
        Assert.Empty(_history.Paths());
    }

    [Fact]
    public async Task ACancelDoesNotFlush()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(3);
        source.BeforeFetch = async _ =>
        {
            if (source.Fetches == 3)
                await cancel.CancelAsync();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BackfillAsync(source, cancellationToken: cancel.Token));

        Assert.Empty(_history.Paths());
        Assert.All(source.Directories, directory => Assert.False(Directory.Exists(directory)));
    }

    [Fact]
    public async Task TempFoldersAreRemoved()
    {
        FakeBackfillSource source = new FakeBackfillSource().AddRuns(2).Add(Run(3), new FakeJob(Job(), BackfillFetchState.Failed));

        await BackfillAsync(source);

        Assert.Equal(3, source.Directories.Count);
        Assert.All(source.Directories, directory => Assert.False(Directory.Exists(directory)));
        Assert.All(source.Directories, directory => Assert.False(Directory.Exists(Path.GetDirectoryName(directory))));
    }
}
