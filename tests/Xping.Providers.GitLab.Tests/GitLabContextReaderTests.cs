// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.GitLab.Tests;

/// <summary>Spec 008 §13's and Spec 049 §12's reader cases, over the recorded fixtures where a run produced the case.</summary>
public sealed class GitLabContextReaderTests
{
    private const string Repository = "xping-fixtures/context-fixtures";
    private const string DiffBaseSha = "37fc48b75073ac5f9055fc88ce9f2757619a5b46";

    private readonly GitLabAdapter _adapter = new();

    public static TheoryData<string> Fixtures => [.. FakeEnvironment.FixtureNames("gitlab")];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheRunIdAndAttemptAreRunCaptures(string fixture)
    {
        FakeEnvironment env = FakeEnvironment.Fixture("gitlab", fixture);
        RunContext captured = RunCapture.Capture(EnvironmentCapture.DetectProvider(env.GetVariable), env.GetVariable)!;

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
        Assert.Equal(new Uri("https://gitlab.com"), context.ServerUrl);
        Assert.Equal(new Uri("https://gitlab.com/api/v4"), context.ApiUrl);
        Assert.Equal(Repository, context.Repository);
        Assert.Equal("3252687798", context.RunId);
        Assert.Null(context.RunAttempt);
        Assert.Equal("feature-a", context.Branch);
        Assert.Equal("main", context.DefaultBranch);
        Assert.Equal(new DiffBase(DiffBaseSha, "main"), context.DiffBase);
        Assert.Equal(new JobIdentity { Name = "record" }, context.Job);

        // A detached pipeline tests the head itself: CI_MERGE_REQUEST_SOURCE_BRANCH_SHA is empty.
        PullRequestRef pr = context.PullRequest!;
        Assert.Equal(1, pr.Number);
        Assert.Equal(("main", "feature-a"), (pr.BaseBranch, pr.HeadBranch));
        Assert.Equal(context.CommitSha, pr.HeadSha);
        Assert.False(pr.IsFork);
        Assert.Equal("Add the cart", pr.Title);
        Assert.Equal("Fixes the cart.\n\nSkip: flaky", pr.Description);
        Assert.Null(pr.Author);
    }

    [Fact]
    public void AMergedResultsPipelineTestsTheMergeCommit()
    {
        ProviderContext context = Read("mr-merged-results").Context;

        Assert.Equal(RunEvent.PullRequest, context.Event);
        Assert.Equal("011337ce0f2da90b475b97767ba19e9f6fc518f7", context.CommitSha);
        Assert.Equal("b68c585190306a2a16d4fb9ef45c6410c52ed317", context.PullRequest!.HeadSha);
    }

    [Fact]
    public void AnEmptyDescriptionIsNullWithoutXPD020()
    {
        ProviderContextRead read = Read("mr-no-description");

        Assert.Equal(string.Empty, Fixture("mr-no-description").GetVariable("CI_MERGE_REQUEST_DESCRIPTION"));
        Assert.Null(read.Context.PullRequest!.Description);
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public void AMissingDescriptionIsNullWithoutXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("mr").With(("CI_MERGE_REQUEST_DESCRIPTION", null)));

        Assert.Null(read.Context.PullRequest!.Description);
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public void ATruncatedDescriptionIsUsedAsIs()
    {
        FakeEnvironment env = Fixture("mr-long-description");

        Assert.Equal("true", env.GetVariable("CI_MERGE_REQUEST_DESCRIPTION_IS_TRUNCATED"));
        Assert.Equal(env.GetVariable("CI_MERGE_REQUEST_DESCRIPTION"), _adapter.ReadContext(env).Context.PullRequest!.Description);
        Assert.Equal(2700, _adapter.ReadContext(env).Context.PullRequest!.Description!.Length);
    }

    [Fact]
    public void AMissingTitleOnAnMrIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("mr").With(("CI_MERGE_REQUEST_TITLE", null)));

        Assert.Null(read.Context.PullRequest!.Title);
        AssertIncomplete(read, "CI_MERGE_REQUEST_TITLE");
    }

    [Fact]
    public void AForkMergeRequestInTheFork()
    {
        FakeEnvironment env = Fixture("mr-fork");
        ProviderContext context = _adapter.ReadContext(env).Context;

        Assert.Equal("contributor/context-fixtures", env.GetVariable("CI_PROJECT_PATH"));
        Assert.Equal(Repository, context.Repository);
        Assert.Null(context.DefaultBranch);
        Assert.True(context.PullRequest!.IsFork);
    }

    [Fact]
    public void AForkPipelineRunInTheParentKnowsTheDefaultBranch()
    {
        ProviderContext context = Read("mr-fork-parent").Context;

        Assert.Equal(Repository, context.Repository);
        Assert.Equal("main", context.DefaultBranch);
        Assert.True(context.PullRequest!.IsFork);
    }

    [Fact]
    public void AChildPipelineOfAnMrIsAPullRequest()
    {
        FakeEnvironment env = Fixture("child-mr");
        ProviderContext context = _adapter.ReadContext(env).Context;

        Assert.Equal("parent_pipeline", env.GetVariable("CI_PIPELINE_SOURCE"));
        Assert.Equal(RunEvent.PullRequest, context.Event);
        Assert.Equal(1, context.PullRequest!.Number);
        Assert.Equal(new DiffBase(DiffBaseSha, "main"), context.DiffBase);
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
    public void AMultiProjectDownstreamIsOther()
    {
        ProviderContext context = _adapter.ReadContext(Fixture("child-push").With(("CI_PIPELINE_SOURCE", "pipeline"))).Context;

        Assert.Equal(RunEvent.Other, context.Event);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void ThePipelineBaseShaIsNotRead()
    {
        ProviderContext context = _adapter.ReadContext(Fixture("merge-train-ff")
            .With(("CI_MERGE_REQUEST_PIPELINE_BASE_SHA", "98742d3eef3f57bb8ec0e0872280b5f0fdbbd692"))).Context;

        Assert.Equal(new DiffBase(DiffBaseSha, "main"), context.DiffBase);
    }

    [Theory]
    [InlineData("merge-train", 2)]
    [InlineData("merge-train-ff", 3)]
    public void AMergeTrainIsAMergeQueueWithItsMergeRequest(string fixture, int number)
    {
        ProviderContext context = Read(fixture).Context;

        Assert.Equal(RunEvent.MergeQueue, context.Event);
        Assert.Equal(number, context.PullRequest!.Number);
        Assert.Equal(Fixture(fixture).GetVariable("CI_MERGE_REQUEST_SOURCE_BRANCH_SHA"), context.PullRequest.HeadSha);
        Assert.Equal(new DiffBase(DiffBaseSha, "main"), context.DiffBase);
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
    }

    [Fact]
    public void ABranchPushWithAnOpenMrHasNoPullRequest()
    {
        FakeEnvironment env = Fixture("push-branch");
        ProviderContext context = _adapter.ReadContext(env).Context;

        Assert.NotNull(env.GetVariable("CI_OPEN_MERGE_REQUESTS"));
        Assert.Equal(RunEvent.Push, context.Event);
        Assert.Null(context.PullRequest);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void AScheduledPipeline()
    {
        ProviderContext context = Read("schedule").Context;

        Assert.Equal(RunEvent.Scheduled, context.Event);
        Assert.True(context.IsDefaultBranchRun);
    }

    [Fact]
    public void AWebPipelineIsManual()
    {
        ProviderContext context = Read("web").Context;

        Assert.Equal(RunEvent.Manual, context.Event);
        Assert.True(context.IsDefaultBranchRun);
    }

    [Theory]
    [InlineData("parallel-1", "parallel", null)]
    [InlineData("parallel-2", "parallel", null)]
    [InlineData("matrix-1", "matrix", "2.7, mysql")]
    [InlineData("matrix-2", "matrix", "2.7, postgres")]
    public void ShardAndMatrixSuffixesAreParsed(string fixture, string name, string? leg) =>
        Assert.Equal(new JobIdentity { Name = name, MatrixLeg = leg }, Read(fixture).Context.Job);

    [Fact]
    public void RunnerTagsAreSorted()
    {
        Assert.Equal(["saas-linux-small-amd64"], Read("mr").Context.Runner.Tags!);
        Assert.Equal(["docker", "linux"], _adapter.ReadContext(Fixture("mr").With(("CI_RUNNER_TAGS", "[\"linux\", \"docker\"]"))).Context.Runner.Tags!);
    }

    [Fact]
    public void RunnerTagsThatAreNotAJsonArrayAreXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("mr").With(("CI_RUNNER_TAGS", "linux, docker")));

        Assert.Null(read.Context.Runner.Tags);
        AssertIncomplete(read, "CI_RUNNER_TAGS");
    }

    [Fact]
    public void TheRunnerNameIsTheTrimmedDescription()
    {
        // gitlab.com's hosted runners end their description with a space.
        Assert.EndsWith(" ", Fixture("mr").GetVariable("CI_RUNNER_DESCRIPTION"), StringComparison.Ordinal);
        Assert.Equal("k8s.saas-linux-small-amd64.runners-manager.gitlab.com/default", Read("mr").Context.Runner.Name);
    }

    [Fact]
    public void TheOsArchitectureAndRunnerTypeComeFromNowhere()
    {
        RunnerFacts runner = Read("mr").Context.Runner;

        Assert.Null(runner.Os);
        Assert.Null(runner.Arch);
        Assert.Null(runner.Type);
    }

    [Fact]
    public void TheJobIdIsTheJobAttempt()
    {
        Assert.Equal("19340571997", Read("push-default").Context.JobAttempt);
        Assert.Equal("19340622017", Read("retry").Context.JobAttempt);
        Assert.Equal(Read("push-default").Context.RunId, Read("retry").Context.RunId);
    }

    [Fact]
    public void StartTimesComeFromEnv()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 16, 23, 28, TimeSpan.Zero), Read("push-default").Context.RunStartedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 16, 28, 26, TimeSpan.Zero), Read("retry").Context.JobStartedAt);
    }

    [Fact]
    public void ATagPipelineIsOther()
    {
        ProviderContext context = Read("tag").Context;

        Assert.Equal(RunEvent.Other, context.Event);
        Assert.Null(context.Branch);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void TheJobIsEnvironmentCapturesReading()
    {
        FakeEnvironment env = Fixture("matrix-1");

        Assert.Equal(EnvironmentCapture.ReadJob(CiProvider.GitLab, env.GetVariable), _adapter.ReadContext(env).Context.Job);
    }

    [Fact]
    public void MalformedIidsAndShasAreXPD020()
    {
        AssertIncomplete(_adapter.ReadContext(Fixture("mr").With(("CI_MERGE_REQUEST_IID", "1a"))), "CI_MERGE_REQUEST_IID");
        AssertIncomplete(_adapter.ReadContext(Fixture("mr").With(("CI_COMMIT_SHA", "not-a-sha"))), "CI_COMMIT_SHA");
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
