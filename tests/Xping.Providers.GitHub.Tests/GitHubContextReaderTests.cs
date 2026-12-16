// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.GitHub.Tests;

public sealed class GitHubContextReaderTests : IDisposable
{
    private const string MergeSha = "b89d81637403980c70713c867dc8bee809bd7347";
    private const string HeadSha = "d71c4a96847327f5880226fd768c59a9fb0d5e05";
    private const string BaseSha = "8d75633d2616fb0c1b798ff0faf0c728114f4077";
    private const string ForkHeadSha = "8023cc341e6028518208f6906a42a309bf6d0228";

    private readonly GitHubAdapter _adapter = new();
    private readonly List<string> _tempFiles = [];

    public static TheoryData<string> Fixtures => [.. FakeEnvironment.FixtureNames("github")];

    public void Dispose()
    {
        foreach (string file in _tempFiles)
            File.Delete(file);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheRunIdAndAttemptAreRunCaptures(string fixture)
    {
        FakeEnvironment env = FakeEnvironment.Fixture("github", fixture);
        RunContext captured = RunCapture.Capture(EnvironmentCapture.DetectProvider(env.GetVariable), env.GetVariable)!;

        RunContext run = ProviderStamping.Run(_adapter.ReadContext(env).Context);

        Assert.Equal((captured.Provider, captured.RunId, captured.RunAttempt), (run.Provider, run.RunId, run.RunAttempt));
        Assert.NotNull(run.RunId);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixtureReadsWithoutXPD020(string fixture) =>
        Assert.Empty(Read(fixture).Diagnostics);

    [Fact]
    public void APullRequestGivesTheMergeCommitAndThePrHead()
    {
        ProviderContext context = Read("pr-same-repo").Context;

        Assert.Equal(RunEvent.PullRequest, context.Event);
        Assert.Equal(new Uri("https://github.com"), context.ServerUrl);
        Assert.Equal(new Uri("https://api.github.com"), context.ApiUrl);
        Assert.Equal("xping-fixtures/context-fixtures", context.Repository);
        Assert.True(context.RepositoryOnProvider);
        Assert.Equal("48531890509", context.RunId);
        Assert.Equal(1, context.RunAttempt);
        Assert.Equal("1", context.JobAttempt);
        Assert.Equal(MergeSha, context.CommitSha);
        Assert.Equal("feature/login", context.Branch);
        Assert.Equal("main", context.DefaultBranch);
        Assert.Equal(new DiffBase(BaseSha, "main"), context.DiffBase);
        Assert.Null(context.TriggeringRun);
        Assert.Null(context.RunStartedAt);
        Assert.Null(context.JobStartedAt);

        PullRequestRef pr = context.PullRequest!;
        Assert.Equal(1, pr.Number);
        Assert.Equal("main", pr.BaseBranch);
        Assert.Equal("feature/login", pr.HeadBranch);
        Assert.Equal(HeadSha, pr.HeadSha);
        Assert.False(pr.IsFork);
        Assert.Equal("Add the login form", pr.Title);
        Assert.Equal("Adds the login form.\n\nCloses #12.", pr.Description);
    }

    [Fact]
    public void TheJobAndRunnerComeFromTheRunner()
    {
        ProviderContext context = Read("pr-same-repo").Context;

        Assert.Equal(new JobIdentity { Name = "record-context.yml:record" }, context.Job);
        Assert.Equal(
            new RunnerFacts(RunnerOs.Linux, RunnerArch.X64, "ubuntu26", null, null, RunnerType.Hosted, "GitHub Actions 1000000012"),
            context.Runner);

        RunnerFacts selfHosted = Read("push-self-hosted").Context.Runner;
        Assert.Equal((RunnerOs.MacOS, RunnerArch.Arm64, RunnerType.SelfHosted), (selfHosted.Os!.Value, selfHosted.Arch!.Value, selfHosted.Type!.Value));
    }

    [Fact]
    public void WithoutTheWorkflowRefTheJobUsesTheWorkflowName()
    {
        ProviderContext context = _adapter.ReadContext(Fixture("pr-same-repo").With(("GITHUB_WORKFLOW_REF", null))).Context;

        Assert.Equal("record-context:record", context.Job?.Name);
    }

    [Fact]
    public void TheTokensArePresentButNotInTheContext()
    {
        ProviderContext context = _adapter.ReadContext(Fixture("pr-same-repo").With(("GITHUB_TOKEN", "ghs_job"))).Context;

        Assert.Equal(new TokenPresence(Api: true, HistoryWriter: false), context.Tokens);
        Assert.Equal(ProviderCapabilities.NotDerived, context.Capabilities);
    }

    [Fact]
    public void AForkPullRequestIsAFork()
    {
        PullRequestRef pr = Read("pr-fork").Context.PullRequest!;

        Assert.True(pr.IsFork);
        Assert.Equal(ForkHeadSha, pr.HeadSha);
        Assert.Equal("fix-readme", pr.HeadBranch);
    }

    [Fact]
    public void AnEmptyDescriptionIsNull()
    {
        PullRequestRef pr = Read("pr-same-repo-empty-body").Context.PullRequest!;

        Assert.Equal("Add a file", pr.Title);
        Assert.Null(pr.Description);
    }

    [Fact]
    public void ADeletedForkIsAFork() =>
        Assert.True(Read("pr-fork-deleted").Context.PullRequest!.IsFork);

    [Fact]
    public void PullRequestTargetHasNoCommitSha()
    {
        ProviderContext context = Read("pr-target").Context;

        Assert.Equal(RunEvent.PullRequest, context.Event);
        Assert.Null(context.CommitSha);
        Assert.Equal(ForkHeadSha, context.PullRequest!.HeadSha);
        Assert.True(context.PullRequest.IsFork);
    }

    [Fact]
    public void AMergeGroupIsAMergeQueueWithItsBase()
    {
        ProviderContext context = Read("merge-group").Context;

        Assert.Equal(RunEvent.MergeQueue, context.Event);
        Assert.Null(context.PullRequest);
        Assert.Equal(new DiffBase(BaseSha, "main"), context.DiffBase);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void APushToTheDefaultBranchIsADefaultBranchRun()
    {
        ProviderContext context = Read("push-default").Context;

        Assert.Equal(RunEvent.Push, context.Event);
        Assert.Equal("main", context.Branch);
        Assert.Equal("main", context.DefaultBranch);
        Assert.Null(context.PullRequest);
        Assert.Null(context.DiffBase);
        Assert.True(context.IsDefaultBranchRun);
    }

    [Fact]
    public void AReRunHasItsAttempt()
    {
        ProviderContext context = Read("rerun").Context;

        Assert.Equal(2, context.RunAttempt);
        Assert.Equal("2", context.JobAttempt);
        Assert.True(context.IsDefaultBranchRun);
    }

    [Fact]
    public void ATagPushIsOther()
    {
        ProviderContext context = Read("push-tag").Context;

        Assert.Equal(RunEvent.Other, context.Event);
        Assert.Null(context.Branch);
        Assert.False(context.IsDefaultBranchRun);
    }

    [Fact]
    public void AScheduleRunsOnTheDefaultBranch()
    {
        ProviderContext context = Read("schedule").Context;

        Assert.Equal(RunEvent.Scheduled, context.Event);
        Assert.Equal("main", context.DefaultBranch);
        Assert.True(context.IsDefaultBranchRun);
    }

    [Fact]
    public void AScheduleWithoutRepositoryTakesItsBranch()
    {
        ProviderContext context = Read("schedule-no-repository").Context;

        Assert.Equal("trunk", context.DefaultBranch);
        Assert.True(context.IsDefaultBranchRun);
    }

    [Fact]
    public void AWorkflowRunTakesThePrAndHeadShaFromThePayload()
    {
        ProviderContext context = Read("workflow-run-pr").Context;

        Assert.Equal(RunEvent.WorkflowRun, context.Event);
        Assert.Null(context.CommitSha);
        Assert.Equal(1, context.PullRequest!.Number);
        Assert.Equal(HeadSha, context.PullRequest.HeadSha);
        Assert.Null(context.PullRequest.Title);
        Assert.Null(context.PullRequest.Author);
    }

    [Fact]
    public void AWorkflowRunTakesPrBranchesFromThePayload()
    {
        PullRequestRef pr = Read("workflow-run-pr").Context.PullRequest!;

        Assert.Equal(("main", "feature/login"), (pr.BaseBranch, pr.HeadBranch));
    }

    [Theory]
    [InlineData("workflow-run-pr", false)]
    [InlineData("workflow-run-fork", true)]
    public void AWorkflowRunKnowsWhetherItIsAFork(string fixture, bool isFork) =>
        Assert.Equal(isFork, Read(fixture).Context.TriggeringRun!.IsFork);

    [Fact]
    public void AForkWorkflowRunHasNoPrInTheContext() =>
        Assert.Null(Read("workflow-run-fork").Context.PullRequest);

    [Fact]
    public void AForkWorkflowRunKeepsItsTriggeringRun()
    {
        Assert.Equal(
            new TriggeringRunRef { HeadSha = ForkHeadSha, HeadRepository = "contributor/context-fixtures", IsFork = true, IsPullRequest = true },
            Read("workflow-run-fork").Context.TriggeringRun);
    }

    [Fact]
    public void AWorkflowRunWithSeveralPullRequestsHasNone()
    {
        string json = File.ReadAllText(EventFile("workflow-run-pr")).Replace(
            "\"pull_requests\": [",
            "\"pull_requests\": [{ \"number\": 7, \"head\": { \"ref\": \"feature/login\" }, \"base\": { \"ref\": \"release\" } },",
            StringComparison.Ordinal);

        Assert.Null(ReadWithEvent("workflow-run-pr", Encoding.UTF8.GetBytes(json)).Context.PullRequest);
    }

    [Fact]
    public void ThePrAuthorComesFromTheEvent() =>
        Assert.Equal(new PullRequestAuthor("maintainer", IsBot: false), Read("pr-same-repo").Context.PullRequest!.Author);

    [Fact]
    public void ABotAuthorIsABot() =>
        Assert.Equal(new PullRequestAuthor("dependabot[bot]", IsBot: true), Read("pr-bot").Context.PullRequest!.Author);

    [Fact]
    public void AWorkflowRunHasNoAuthor() =>
        Assert.Null(Read("workflow-run-pr").Context.PullRequest!.Author);

    [Fact]
    public void AnEmuLoginIsRead() =>
        Assert.Equal(new PullRequestAuthor("jdoe_acme", IsBot: false), WithLogin("jdoe_acme").Context.PullRequest!.Author);

    [Theory]
    [InlineData("has space")]
    [InlineData("@octocat")]
    [InlineData("octo/cat")]
    public void AMalformedLoginIsNullWithoutXPD020(string login)
    {
        ProviderContextRead read = WithLogin(login);

        Assert.Null(read.Context.PullRequest!.Author);
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public void AMissingEventFileGivesXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(
            Fixture("pr-same-repo").With(("GITHUB_EVENT_PATH", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json"))));

        AssertIncomplete(read, "GITHUB_EVENT_PATH");
        Assert.Null(read.Context.PullRequest);
        Assert.Null(read.Context.DefaultBranch);
        Assert.Equal(MergeSha, read.Context.CommitSha);
        Assert.Equal(new DiffBase(null, "main"), read.Context.DiffBase);
    }

    [Fact]
    public void AnUnsetEventPathGivesXPD020() =>
        AssertIncomplete(_adapter.ReadContext(Fixture("push-default").With(("GITHUB_EVENT_PATH", null))), "GITHUB_EVENT_PATH");

    [Fact]
    public void AnEventFileThatIsNotJsonGivesXPD020() =>
        AssertIncomplete(ReadWithEvent("pr-same-repo", "{ not json"u8.ToArray()), "GITHUB_EVENT_PATH");

    [Fact]
    public void AnOversizedEventFileIsNotRead()
    {
        string path = TempFile();
        using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
            file.SetLength(GitHubEventPayload.MaxBytes + 1);

        ProviderContextRead read = _adapter.ReadContext(Fixture("pr-same-repo").With(("GITHUB_EVENT_PATH", path)));

        AssertIncomplete(read, "GITHUB_EVENT_PATH");
        Assert.Null(read.Context.PullRequest);
    }

    [Fact]
    public void AnEventFileWithABomReads()
    {
        byte[] json = [0xEF, 0xBB, 0xBF, .. File.ReadAllBytes(EventFile("pr-same-repo"))];

        ProviderContextRead read = ReadWithEvent("pr-same-repo", json);

        Assert.Empty(read.Diagnostics);
        Assert.Equal(1, read.Context.PullRequest!.Number);
    }

    [Fact]
    public void ALongDescriptionIsCutAtACodePointBoundary()
    {
        string body = new string('a', PullRequestRef.MaxDescriptionLength - 1) + "\U0001F600" + "tail";
        string json = File.ReadAllText(EventFile("pr-same-repo")).Replace(
            "\"body\": \"Adds the login form.\\n\\nCloses #12.\"",
            "\"body\": \"" + body + "\"",
            StringComparison.Ordinal);

        string? description = ReadWithEvent("pr-same-repo", Encoding.UTF8.GetBytes(json)).Context.PullRequest!.Description;

        Assert.Equal(new string('a', PullRequestRef.MaxDescriptionLength - 1), description);
    }

    [Fact]
    public void AMalformedPrHeadShaIsNullWithXPD020()
    {
        string json = File.ReadAllText(EventFile("pr-same-repo")).Replace(HeadSha, "not-a-sha", StringComparison.Ordinal);

        ProviderContextRead read = ReadWithEvent("pr-same-repo", Encoding.UTF8.GetBytes(json));

        Assert.Null(read.Context.PullRequest!.HeadSha);
        AssertIncomplete(read, "pull_request.head.sha");
    }

    [Fact]
    public void AMalformedServerUrlIsNullWithXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("push-default").With(("GITHUB_SERVER_URL", "github.com")));

        Assert.Null(read.Context.ServerUrl);
        AssertIncomplete(read, "GITHUB_SERVER_URL");
    }

    [Fact]
    public void AMissingRefTypeIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("push-default").With(("GITHUB_REF_TYPE", null)));

        Assert.Null(read.Context.Branch);
        AssertIncomplete(read, "GITHUB_REF_TYPE");
    }

    [Fact]
    public void AnEmptyEnvironmentIsStillAGitHubContext()
    {
        ProviderContextRead read = _adapter.ReadContext(new FakeEnvironment());

        Assert.Equal(CiProvider.GitHub, read.Context.Provider);
        Assert.Equal(RunEvent.Other, read.Context.Event);
        Assert.Equal("1", read.Context.JobAttempt);
        AssertIncomplete(read, "GITHUB_SERVER_URL");
    }

    private static FakeEnvironment Fixture(string name) => FakeEnvironment.Fixture("github", name);

    private static string EventFile(string name) => FakeEnvironment.File("github", name, "event.json");

    private static void AssertIncomplete(ProviderContextRead read, string variable)
    {
        Diagnostic diagnostic = Assert.Single(read.Diagnostics);
        Assert.Equal(DiagnosticCodes.ProviderContextIncomplete, diagnostic.Code);
        Assert.Contains(variable, diagnostic.Message, StringComparison.Ordinal);
    }

    private ProviderContextRead Read(string fixture) => _adapter.ReadContext(Fixture(fixture));

    private ProviderContextRead WithLogin(string login)
    {
        JsonNode payload = JsonNode.Parse(File.ReadAllText(EventFile("pr-same-repo")))!;
        payload["pull_request"]!["user"]!["login"] = login;
        return ReadWithEvent("pr-same-repo", Encoding.UTF8.GetBytes(payload.ToJsonString()));
    }

    private ProviderContextRead ReadWithEvent(string fixture, byte[] json)
    {
        string path = TempFile();
        File.WriteAllBytes(path, json);
        return _adapter.ReadContext(Fixture(fixture).With(("GITHUB_EVENT_PATH", path)));
    }

    private string TempFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "xping-event-" + Guid.NewGuid().ToString("N") + ".json");
        _tempFiles.Add(path);
        return path;
    }
}
