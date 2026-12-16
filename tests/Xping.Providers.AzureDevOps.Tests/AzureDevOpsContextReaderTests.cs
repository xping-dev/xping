// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.AzureDevOps.Tests;

public sealed class AzureDevOpsContextReaderTests
{
    private const string MergeSha = "5f1c0e8a9b7d6c5e4f3a2b1c0d9e8f7a6b5c4d3e";
    private const string HeadSha = "9c8b7a6f5e4d3c2b1a0f9e8d7c6b5a4f3e2d1c0b";

    private readonly AzureDevOpsAdapter _adapter = new();

    public static TheoryData<string> Fixtures => [.. FakeEnvironment.FixtureNames("azure-devops")];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheRunIdAndAttemptAreRunCaptures(string fixture)
    {
        FakeEnvironment env = FakeEnvironment.Fixture("azure-devops", fixture);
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
    public void APullRequestBuildHasARefOnlyDiffBase()
    {
        ProviderContext context = Read("pr").Context;

        Assert.Equal(RunEvent.PullRequest, context.Event);
        Assert.Equal(new Uri("https://dev.azure.com/acme/"), context.ServerUrl);
        Assert.Equal(context.ServerUrl, context.ApiUrl);
        Assert.Equal("acme/Shop/web", context.Repository);
        Assert.True(context.RepositoryOnProvider);
        Assert.Equal("Shop", context.RunProject);
        Assert.Equal("4321", context.RunId);
        Assert.Equal("2", context.JobAttempt);
        Assert.Equal("3f2504e0-4f89-11d3-9a0c-0305e82c3301", context.JobId);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 9, 15, 2, TimeSpan.Zero), context.RunStartedAt);
        Assert.Null(context.JobStartedAt);
        Assert.Equal(MergeSha, context.CommitSha);
        Assert.Equal("feature/login", context.Branch);
        Assert.Equal(new DiffBase(null, "main"), context.DiffBase);

        PullRequestRef pr = context.PullRequest!;
        Assert.Equal(77, pr.Number);
        Assert.Equal(("main", "feature/login"), (pr.BaseBranch, pr.HeadBranch));
        Assert.Equal(HeadSha, pr.HeadSha);
        Assert.False(pr.IsFork);
        Assert.Null(pr.Title);
        Assert.Null(pr.Description);
    }

    [Fact]
    public void TheJobAndRunnerComeFromTheAgent()
    {
        ProviderContext context = Read("pr").Context;

        Assert.Equal(new JobIdentity { Name = "web-ci:Test:unit", MatrixLeg = "linux_net8" }, context.Job);
        Assert.Equal(new RunnerFacts(RunnerOs.Linux, RunnerArch.X64, "ubuntu24", null, null, null, "Hosted Agent"), context.Runner);
    }

    [Theory]
    [InlineData("pr-fork", "web-ci:Job")]
    [InlineData("ci", "shop-ci:Build:Test")]
    [InlineData("tag", "web-release:release")]
    public void PlainJobsAndParallelSlicesHaveNoMatrixLeg(string fixture, string name) =>
        Assert.Equal(new JobIdentity { Name = name }, Read(fixture).Context.Job);

    [Fact]
    public void AForkBuild()
    {
        ProviderContext context = Read("pr-fork").Context;

        Assert.True(context.PullRequest!.IsFork);
        Assert.Equal("fix-typo", context.PullRequest.HeadBranch);

        // The pipeline's project is not the repo's.
        Assert.Equal("acme/Online Shop/web", context.Repository);
        Assert.Equal("Pipelines", context.RunProject);
    }

    [Fact]
    public void AnIndividualCiBuild()
    {
        ProviderContext context = Read("ci").Context;

        Assert.Equal(RunEvent.Push, context.Event);
        Assert.Equal("main", context.Branch);
        Assert.Null(context.PullRequest);
        Assert.Null(context.DiffBase);
        Assert.Equal("Default Collection/Online Shop/Online Shop", context.Repository);
        Assert.Equal((RunnerOs.MacOS, RunnerArch.Arm64), (context.Runner.Os!.Value, context.Runner.Arch!.Value));
    }

    [Fact]
    public void TheDefaultBranchIsUnknownWithoutTheApi()
    {
        ProviderContext context = Read("ci").Context;

        Assert.Null(context.DefaultBranch);
        Assert.Null(context.IsDefaultBranchRun);
    }

    [Fact]
    public void ATagBuildIsOtherWithNoBranch()
    {
        ProviderContext context = Read("tag").Context;

        Assert.Equal(RunEvent.Other, context.Event);
        Assert.Null(context.Branch);
    }

    [Theory]
    [InlineData("Schedule", RunEvent.Scheduled)]
    [InlineData("Manual", RunEvent.Manual)]
    [InlineData("BatchedCI", RunEvent.Push)]
    [InlineData("ResourceTrigger", RunEvent.Other)]
    public void TheBuildReasonIsTheEvent(string reason, RunEvent expected) =>
        Assert.Equal(expected, _adapter.ReadContext(Fixture("ci").With(("BUILD_REASON", reason))).Context.Event);

    [Theory]
    [InlineData("https://dev.azure.com/acme/", "acme")]
    [InlineData("https://dev.azure.com/acme%20corp/", "acme corp")]
    [InlineData("https://acme.visualstudio.com/", "acme")]
    [InlineData("https://acme.visualstudio.com/DefaultCollection/", "acme")]
    [InlineData("https://tfs.example.com/tfs/Default%20Collection/", "Default Collection")]
    [InlineData("http://tfs.example.com:8080/tfs/Fabrikam", "Fabrikam")]
    [InlineData("https://dev.azure.com/", null)]
    [InlineData("https://tfs.example.com/", null)]
    [InlineData("https://a.b.visualstudio.com/", null)]
    public void TheOrgComesFromEveryCollectionUriShape(string collection, string? organization)
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("pr")
            .With(("SYSTEM_COLLECTIONURI", collection), ("BUILD_REPOSITORY_URI", null)));

        Assert.Equal(organization, AzureDevOpsContextReader.OrganizationOf(new Uri(collection)));
        Assert.Equal(organization is null ? null : organization + "/Shop/web", read.Context.Repository);
        if (organization is null)
            AssertIncomplete(read, "SYSTEM_COLLECTIONURI");
        else
            Assert.Empty(read.Diagnostics);
    }

    [Theory]
    [InlineData("https://dev.azure.com/acme/", "https://acme@dev.azure.com/acme/_git/Shop")]
    [InlineData("https://acme.visualstudio.com/", "https://acme.visualstudio.com/_git/Shop")]
    [InlineData("https://tfs.example.com/tfs/acme/", "https://tfs.example.com/tfs/acme/_git/Shop")]
    public void ARepoNamedLikeItsProjectHasAShortUri(string collection, string repository)
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("pr").With(
            ("SYSTEM_COLLECTIONURI", collection),
            ("SYSTEM_TEAMPROJECT", "Pipelines"),
            ("BUILD_REPOSITORY_NAME", "Shop"),
            ("BUILD_REPOSITORY_URI", repository)));

        Assert.Equal("acme/Shop/Shop", read.Context.Repository);
        Assert.Equal("Pipelines", read.Context.RunProject);
        Assert.Empty(read.Diagnostics);
    }

    [Theory]
    [InlineData("https://dev.azure.com/acme/Online%20Shop/_git/web", "Online Shop")]
    [InlineData("https://elsewhere.example.com/acme/Other/_git/web", "Shop")]
    [InlineData("http://dev.azure.com/acme/Other/_git/web", "Shop")]
    [InlineData("https://dev.azure.com/contoso/Other/_git/web", "Shop")]
    [InlineData("https://dev.azure.com/acme/Other/more/_git/web", "Shop")]
    [InlineData("https://dev.azure.com/acme/Other/_git/web/more", "Shop")]
    [InlineData("not a url", "Shop")]
    [InlineData(null, "Shop")]
    public void OnlyARepoUriInTheCollectionNamesItsProject(string? repository, string project) =>
        Assert.Equal(
            "acme/" + project + "/web",
            _adapter.ReadContext(Fixture("pr").With(("BUILD_REPOSITORY_URI", repository))).Context.Repository);

    [Fact]
    public void AMalformedCollectionUriIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("pr").With(("SYSTEM_COLLECTIONURI", "dev.azure.com/acme")));

        Assert.Null(read.Context.ServerUrl);
        Assert.Null(read.Context.Repository);
        AssertIncomplete(read, "SYSTEM_COLLECTIONURI");
    }

    [Fact]
    public void AGitHubRepoBuildIsUnsupportedForComments()
    {
        ProviderContext context = Read("github-pr").Context with { Tokens = new TokenPresence(Api: true, HistoryWriter: true) };

        Assert.False(context.RepositoryOnProvider);
        Assert.Equal("acme/Shop/acme/widgets", context.Repository);
        Assert.Equal(42, context.PullRequest!.Number);
        Assert.Equal(("main", "feature/login"), (context.PullRequest.BaseBranch, context.PullRequest.HeadBranch));

        ProviderCapabilities capabilities = ProviderCapabilities.From(context, NoProviderApi.Instance);
        Assert.Equal(CapabilityReason.UnsupportedRepository, capabilities.Comment.Reason);
        Assert.Equal(CapabilityReason.UnsupportedRepository, capabilities.ApiLookups.Reason);
    }

    [Fact]
    public void AMissingRepositoryProviderIsOnTheProviderWithXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("ci").With(("BUILD_REPOSITORY_PROVIDER", null)));

        Assert.True(read.Context.RepositoryOnProvider);
        AssertIncomplete(read, "BUILD_REPOSITORY_PROVIDER");
    }

    [Fact]
    public void AMissingPullRequestSourceBranchIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("pr").With(("SYSTEM_PULLREQUEST_SOURCEBRANCH", null)));

        Assert.Null(read.Context.Branch);
        Assert.Null(read.Context.PullRequest!.HeadBranch);
        AssertIncomplete(read, "SYSTEM_PULLREQUEST_SOURCEBRANCH");
    }

    [Fact]
    public void AMissingSourceBranchOnACiBuildIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("ci").With(("BUILD_SOURCEBRANCH", null)));

        Assert.Null(read.Context.Branch);
        AssertIncomplete(read, "BUILD_SOURCEBRANCH");
    }

    [Fact]
    public void AMalformedJobIdIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("ci").With(("SYSTEM_JOBID", "job-1")));

        Assert.Null(read.Context.JobId);
        AssertIncomplete(read, "SYSTEM_JOBID");
    }

    private static FakeEnvironment Fixture(string name) => FakeEnvironment.Fixture("azure-devops", name);

    private static void AssertIncomplete(ProviderContextRead read, string variable)
    {
        Diagnostic diagnostic = Assert.Single(read.Diagnostics);
        Assert.Equal(DiagnosticCodes.ProviderContextIncomplete, diagnostic.Code);
        Assert.Contains(variable, diagnostic.Message, StringComparison.Ordinal);
    }

    private ProviderContextRead Read(string fixture) => _adapter.ReadContext(Fixture(fixture));
}
