// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.GitLab.Tests;

public sealed class GitLabContextReaderTests
{
    private const string HeadSha = "9c8b7a6f5e4d3c2b1a0f9e8d7c6b5a4f3e2d1c0b";
    private const string BaseSha = "0a1b2c3d4e5f60718293a4b5c6d7e8f901234567";
    private const string ForkHeadSha = "1d2c3b4a5f6e7d8c9b0a1f2e3d4c5b6a7f8e9d0c";

    private readonly GitLabAdapter _adapter = new();

    public static TheoryData<string> Fixtures => [.. FakeEnvironment.FixtureNames("gitlab")];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheRunIdAndAttemptAreRunCaptures(string fixture)
    {
        FakeEnvironment env = FakeEnvironment.Fixture("gitlab", fixture);
        RunContext captured = RunCapture.Capture(CiProvider.GitLab, env.GetVariable)!;

        RunContext run = ProviderStamping.Run(_adapter.ReadContext(env).Context);

        Assert.Equal((captured.Provider, captured.RunId, captured.RunAttempt), (run.Provider, run.RunId, run.RunAttempt));
        Assert.NotNull(run.RunId);
        Assert.Null(run.RunAttempt);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixtureReadsWithoutXPD020(string fixture) =>
        Assert.Empty(Read(fixture).Diagnostics);

    [Fact]
    public void AMergeRequestPipeline()
    {
        ProviderContext context = Read("mr").Context;

        Assert.Equal(RunEvent.PullRequest, context.Event);
        Assert.Equal(new Uri("https://gitlab.example.com"), context.ServerUrl);
        Assert.Equal(new Uri("https://gitlab.example.com/api/v4"), context.ApiUrl);
        Assert.Equal("acme/platform/widgets", context.Repository);
        Assert.Equal("500100", context.RunId);
        Assert.Null(context.RunAttempt);
        Assert.Equal(HeadSha, context.CommitSha);
        Assert.Equal("feature/login", context.Branch);
        Assert.Equal("main", context.DefaultBranch);
        Assert.Equal(new DiffBase(BaseSha, "main"), context.DiffBase);
        Assert.Equal(new JobIdentity { Name = "test" }, context.Job);
        Assert.Equal("shared-runner-3", context.Runner.Name);

        PullRequestRef pr = context.PullRequest!;
        Assert.Equal(17, pr.Number);
        Assert.Equal(("main", "feature/login"), (pr.BaseBranch, pr.HeadBranch));
        Assert.Equal(HeadSha, pr.HeadSha);
        Assert.False(pr.IsFork);
        Assert.Equal("Add the login form", pr.Title);
        Assert.Equal("Adds the login form.", pr.Description);
        Assert.Null(pr.Author);
    }

    [Fact]
    public void AForkMergeRequest()
    {
        ProviderContext context = Read("mr-fork").Context;

        Assert.Equal("acme/widgets", context.Repository);
        Assert.Equal("main", context.DefaultBranch);
        Assert.True(context.PullRequest!.IsFork);
        Assert.Equal(ForkHeadSha, context.PullRequest.HeadSha);
        Assert.Null(context.PullRequest.Description);
    }

    [Fact]
    public void AForkPipelineNamesTheTargetProject()
    {
        FakeEnvironment env = FakeEnvironment.Fixture("gitlab", "mr-fork-in-fork");
        ProviderContext context = _adapter.ReadContext(env).Context;

        Assert.Equal("acme/widgets", context.Repository);
        Assert.Null(context.DefaultBranch);
        Assert.True(context.PullRequest!.IsFork);
        Assert.Null(_adapter.ReadSecrets(env).HistoryReader);
    }

    [Fact]
    public void AChildPipelineOfAnMrIsAPullRequest()
    {
        ProviderContext context = Read("child-mr").Context;

        Assert.Equal(RunEvent.PullRequest, context.Event);
        Assert.Equal(17, context.PullRequest!.Number);
    }

    [Fact]
    public void AChildPipelineOfAMergeTrainIsAMergeQueue()
    {
        ProviderContext context = _adapter.ReadContext(Fixture("child-mr").With(("CI_MERGE_REQUEST_EVENT_TYPE", "merge_train"))).Context;

        Assert.Equal(RunEvent.MergeQueue, context.Event);
    }

    [Fact]
    public void AChildPipelineOfABranchIsOther()
    {
        ProviderContext context = Read("child-push").Context;

        Assert.Equal(RunEvent.Other, context.Event);
        Assert.Null(context.PullRequest);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void AMergeTrainIsAMergeQueueWithItsMergeRequest()
    {
        ProviderContext context = Read("merge-train").Context;

        Assert.Equal(RunEvent.MergeQueue, context.Event);
        Assert.Equal(17, context.PullRequest!.Number);
        Assert.Equal(HeadSha, context.PullRequest.HeadSha);
        Assert.Equal(new DiffBase(BaseSha, "main"), context.DiffBase);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void ADefaultBranchPush()
    {
        ProviderContext context = Read("push-default").Context;

        Assert.Equal(RunEvent.Push, context.Event);
        Assert.Equal("main", context.Branch);
        Assert.Null(context.PullRequest);
        Assert.Null(context.DiffBase);
        Assert.True(context.IsDefaultBranchRun);
        Assert.Equal(new JobIdentity { Name = "rspec", MatrixLeg = "2.7, mysql" }, context.Job);
    }

    [Fact]
    public void AScheduledPipeline()
    {
        ProviderContext context = Read("schedule").Context;

        Assert.Equal(RunEvent.Scheduled, context.Event);
        Assert.True(context.IsDefaultBranchRun);
        Assert.Equal(new JobIdentity { Name = "test" }, context.Job);
    }

    [Fact]
    public void AWebPipelineIsManual()
    {
        ProviderContext context = Read("manual").Context;

        Assert.Equal(RunEvent.Manual, context.Event);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void RunnerTagsAreSorted()
    {
        Assert.Equal(["docker", "linux"], Read("mr").Context.Runner.Tags!);
        Assert.Equal(["large", "linux"], Read("push-default").Context.Runner.Tags!);
    }

    [Fact]
    public void RunnerTagsThatAreNotAJsonArrayAreXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("mr").With(("CI_RUNNER_TAGS", "linux, docker")));

        Assert.Null(read.Context.Runner.Tags);
        AssertIncomplete(read, "CI_RUNNER_TAGS");
    }

    [Fact]
    public void TheOsAndArchitectureComeFromTheProcess()
    {
        RunnerFacts runner = Read("mr").Context.Runner;

        Assert.Null(runner.Os);
        Assert.Null(runner.Arch);
    }

    [Fact]
    public void TheJobIdIsTheJobAttempt() =>
        Assert.Equal("8800100", Read("mr").Context.JobAttempt);

    [Fact]
    public void StartTimesComeFromEnv()
    {
        ProviderContext context = Read("push-default").Context;

        Assert.Equal(new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.Zero), context.RunStartedAt);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 14, 2, 10, TimeSpan.Zero), context.JobStartedAt);
        Assert.Equal(TimeSpan.Zero, context.JobStartedAt!.Value.Offset);
    }

    [Fact]
    public void ATagPipelineIsOther()
    {
        ProviderContext context = Read("tag").Context;

        Assert.Equal(RunEvent.Other, context.Event);
        Assert.Null(context.Branch);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Theory]
    [InlineData("test", null, null, "test", null)]
    [InlineData("test 2/3", "2", "3", "test", null)]
    [InlineData("build 1/2", null, null, "build 1/2", null)]
    [InlineData("rspec: [2.7, mysql]", null, null, "rspec", "2.7, mysql")]
    [InlineData("rspec: [2.7, mysql] 1/2", "1", "2", "rspec", "2.7, mysql")]
    [InlineData("deploy [prod]", null, null, "deploy", "prod")]
    [InlineData("  ", null, null, null, null)]
    public void TheJobNameDropsShardsAndSplitsOffTheMatrixLeg(string jobName, string? index, string? total, string? name, string? leg) =>
        Assert.Equal(new JobIdentity { Name = name, MatrixLeg = leg }, GitLabContextReader.JobOf(jobName, index, total));

    [Fact]
    public void TheGitLabJobTokenIsNeverTheApiToken()
    {
        ProviderContext context = _adapter.ReadContext(Fixture("mr").With(("CI_JOB_TOKEN", "glcbt-job"))).Context;

        Assert.Equal(TokenPresence.None, context.Tokens);
    }

    private static FakeEnvironment Fixture(string name) => FakeEnvironment.Fixture("gitlab", name);

    private static void AssertIncomplete(ProviderContextRead read, string variable)
    {
        Diagnostic diagnostic = Assert.Single(read.Diagnostics);
        Assert.Equal(DiagnosticCodes.ProviderContextIncomplete, diagnostic.Code);
        Assert.Contains(variable, diagnostic.Message, StringComparison.Ordinal);
    }

    private ProviderContextRead Read(string fixture) => _adapter.ReadContext(Fixture(fixture));
}
