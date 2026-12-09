// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Backfill;
using Xping.Core.Runs;
using Xping.Providers;
using Xping.Providers.Backfill;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Cli.Tests.Backfill;

/// <summary>Spec 052 §12.1: the pure parts of <c>backfill</c>.</summary>
public sealed class BackfillRunsTests
{
    private static readonly string Sha = new('a', 40);
    private static readonly DateTimeOffset Since = new(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Until = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly ProviderContext Context = new()
    {
        Provider = CiProvider.GitHub,
        Event = RunEvent.Manual,
        Repository = "acme/shop",
        Branch = "main",
        DefaultBranch = "main",
    };

    private static BackfillRun Run(
        RunEvent @event = RunEvent.Push,
        string repository = "acme/shop",
        string branch = "main",
        PullRequestInfo? pullRequest = null,
        string? sha = null,
        string runId = "1234",
        DateTimeOffset? startedAt = null,
        CiProvider provider = CiProvider.GitHub) => new(
        new RunContext
        {
            Provider = provider,
            Repository = repository,
            RunId = runId,
            CommitSha = sha ?? Sha,
            Branch = branch,
            PullRequest = pullRequest,
        },
        @event,
        startedAt ?? Since.AddDays(10),
        "run");

    private static BackfillJob Job(
        string jobAttempt = "1", int? runAttempt = 1, DateTimeOffset? jobStartedAt = null, DateTimeOffset? attemptStartedAt = null) =>
        new(runAttempt, jobAttempt, jobStartedAt, new JobIdentity { Name = "test" }, null, KeyIsExact: true, "job", attemptStartedAt);

    [Fact]
    public void RunsInHistoryComeFromThePathPrefix()
    {
        string other = new('b', 64);

        IReadOnlySet<(string CommitSha, string RunId)> runs = BackfillRuns.InHistory(
        [
            $"runs/{Sha}-1234-1-0a1b2c3d.json",
            $"runs/{Sha}-1234-2-0a1b2c3d.json",
            $"runs/{other}-77-12345678-deadbeef.json",
        ]);

        Assert.Equal([(Sha, "1234"), (other, "77")], runs.OrderBy(run => run.RunId, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("runs/abc-1234-1-0a1b2c3d.json")]
    [InlineData("runs/notarun.json")]
    [InlineData("stats/state.json")]
    [InlineData("runs/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-12a4-1-0a1b2c3d.json")]
    [InlineData("runs/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-1234.json")]
    [InlineData("runs/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa--1-0a1b2c3d.json")]
    public void AnUnparsablePathIsIgnored(string path) =>
        Assert.Empty(BackfillRuns.InHistory([path]));

    public static TheoryData<string, BackfillRun> SkippedRuns() => new()
    {
        { "event", Run(RunEvent.WorkflowRun) },
        { "event", Run(RunEvent.Other) },
        { "event", Run(RunEvent.PullRequest) },
        { "repository", Run(repository: "acme/fork") },
        { "provider", Run(provider: CiProvider.GitLab) },
        { "branch", Run(branch: "release") },
        { "pullRequest", Run(pullRequest: new PullRequestInfo { Number = 7 }) },
        { "commitSha", Run(sha: "abc1234") },
        { "runId", Run(runId: "12a4") },
        { "runId", Run(runId: "123456789012345678901") },
        { "runStartedAt", Run(startedAt: Since.AddSeconds(-1)) },
        { "runStartedAt", Run(startedAt: Until) },
    };

    [Theory]
    [MemberData(nameof(SkippedRuns))]
    public void EachCheckSkipsTheRun(string field, BackfillRun run) =>
        Assert.Contains(field, BackfillRuns.Check(run, Context, Since, Until), StringComparison.Ordinal);

    [Theory]
    [InlineData(RunEvent.Push)]
    [InlineData(RunEvent.Scheduled)]
    [InlineData(RunEvent.Manual)]
    public void ADefaultBranchRunPasses(RunEvent @event)
    {
        Assert.Null(BackfillRuns.Check(Run(@event), Context, Since, Until));
        Assert.Null(BackfillRuns.Check(Run(startedAt: Since), Context, Since, Until));
    }

    [Fact]
    public void EachJobCheckSkipsTheRun()
    {
        BackfillRun run = Run();
        BackfillRun noStart = run with { RunStartedAt = null };

        Assert.Contains("jobAttempt", BackfillRuns.CheckJobs(run, [Job(jobAttempt: "1a")], Since), StringComparison.Ordinal);
        Assert.Contains("runAttempt", BackfillRuns.CheckJobs(run, [Job(runAttempt: 0)], Since), StringComparison.Ordinal);
        Assert.Contains("jobStartedAt", BackfillRuns.CheckJobs(noStart, [Job()], Since), StringComparison.Ordinal);
        Assert.Contains("jobStartedAt", BackfillRuns.CheckJobs(noStart, [Job(jobStartedAt: Since.AddDays(-1))], Since), StringComparison.Ordinal);
        Assert.Contains(
            "attemptStartedAt", BackfillRuns.CheckJobs(run, [Job(attemptStartedAt: run.RunStartedAt!.Value.AddMinutes(-1))], Since), StringComparison.Ordinal);
        Assert.Null(BackfillRuns.CheckJobs(noStart, [Job(jobStartedAt: Since), Job(runAttempt: null, jobStartedAt: Since.AddDays(1))], Since));
    }

    [Fact]
    public void AJobOrAttemptInTheSettleTimeIsNotABug()
    {
        Assert.True(BackfillRuns.InSettleTime([Job(), Job(jobStartedAt: Until)], Until));
        Assert.True(BackfillRuns.InSettleTime([Job(attemptStartedAt: Until.AddHours(1))], Until));
        Assert.False(BackfillRuns.InSettleTime([Job(jobStartedAt: Until.AddTicks(-1))], Until));
    }

    [Fact]
    public void AMissingSourcePartLeavesTheKeyCoarser()
    {
        BackfillJob full = Job() with
        {
            Job = new JobIdentity { Name = "test", MatrixLeg = "net8" },
            Runner = RunnerFacts.Unknown with { Os = RunnerOs.Linux, Arch = RunnerArch.X64 },
        };

        SessionEnvironment exact = BackfillRuns.Environment(full);
        SessionEnvironment noLeg = BackfillRuns.Environment(full with { Job = new JobIdentity { Name = "test" } });
        SessionEnvironment noRunner = BackfillRuns.Environment(full with { Runner = null });

        Assert.Equal("linux-x64/job:test/leg:net8", exact.Key);
        Assert.Equal("linux-x64/job:test", noLeg.Key);
        Assert.Equal(EnvironmentKey.Build(null, full.Job), noRunner.Key);
        Assert.Null(noRunner.RunnerClass);
    }

    [Fact]
    public void TheBackfillMachinesHostIsNeverUsed()
    {
        SessionEnvironment environment = BackfillRuns.Environment(Job() with { Runner = null });

        Assert.Null(environment.RunnerClass?.Os);
        Assert.Null(environment.RunnerClass?.Arch);
        Assert.Null(environment.Runner?.CpuCount);
        Assert.Equal("job:test", environment.Key);
    }
}
