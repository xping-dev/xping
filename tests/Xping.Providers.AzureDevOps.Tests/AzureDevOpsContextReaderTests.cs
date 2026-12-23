// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.AzureDevOps.Tests;

public sealed class AzureDevOpsContextReaderTests
{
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

        Assert.Equal(new DiffBase(null, "main"), context.DiffBase);
        Assert.NotEqual(context.CommitSha, context.PullRequest!.HeadSha);
        Assert.Null(context.PullRequest.Title);
        Assert.Null(context.PullRequest.Description);
    }

    [Theory]
    [InlineData("ci-default", "record-context:Test:unit", null)]
    [InlineData("no-stages", "record-no-stages:unit", null)]
    [InlineData("matrix-leg1", "record-jobs:Test:matrix", "leg1")]
    [InlineData("matrix-leg2", "record-jobs:Test:matrix", "leg2")]
    [InlineData("parallel-1", "record-jobs:Test:shards", null)]
    [InlineData("parallel-2", "record-jobs:Test:shards", null)]
    public void OnlyAMatrixJobHasALeg(string fixture, string name, string? leg) =>
        Assert.Equal(new JobIdentity { Name = name, MatrixLeg = leg }, Read(fixture).Context.Job);

    [Fact]
    public void ARetryIsAnotherAttemptOfTheJob()
    {
        ProviderContext retry = Read("retry").Context;
        ProviderContext other = Read("windows").Context;

        Assert.Equal("2", retry.JobAttempt);
        Assert.Equal(other.RunId, retry.RunId);
    }

    [Fact]
    public void AForkBuildNamesTheBaseRepository()
    {
        ProviderContext context = Read("pr-fork").Context;

        Assert.True(context.PullRequest!.IsFork);
        Assert.Equal("xping-fixtures/ContextFixtures/context-fixtures", context.Repository);
    }

    [Fact]
    public void ACrossProjectRepoNamesItsOwnProject()
    {
        ProviderContext context = Read("cross-project").Context;

        Assert.Equal("xping-fixtures/ContextFixtures/context-fixtures", context.Repository);
        Assert.Equal("OpsFixtures", context.RunProject);
    }

    [Fact]
    public void AServerBuildNamesItsCollection()
    {
        ProviderContext context = _adapter.ReadContext(Fixture("ci-default").With(
            ("SYSTEM_COLLECTIONURI", "https://tfs.example.com/tfs/Default%20Collection/"),
            ("SYSTEM_TEAMPROJECT", "Online Shop"),
            ("BUILD_REPOSITORY_NAME", "Online Shop"),
            ("BUILD_REPOSITORY_URI", "https://tfs.example.com/tfs/Default%20Collection/_git/Online%20Shop"))).Context;

        Assert.Equal("Default Collection/Online Shop/Online Shop", context.Repository);
    }

    [Fact]
    public void TheDefaultBranchIsUnknownWithoutTheApi()
    {
        ProviderContext context = Read("ci-default").Context;

        Assert.Null(context.DefaultBranch);
        Assert.Null(context.IsDefaultBranchRun);
    }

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
        Assert.Equal(organization is null ? null : organization + "/ContextFixtures/context-fixtures", read.Context.Repository);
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
    [InlineData("https://dev.azure.com/xping-fixtures/Online%20Shop/_git/web", "Online Shop")]
    [InlineData("https://elsewhere.example.com/xping-fixtures/Other/_git/web", "ContextFixtures")]
    [InlineData("http://dev.azure.com/xping-fixtures/Other/_git/web", "ContextFixtures")]
    [InlineData("https://dev.azure.com/contoso/Other/_git/web", "ContextFixtures")]
    [InlineData("https://dev.azure.com/xping-fixtures/Other/more/_git/web", "ContextFixtures")]
    [InlineData("https://dev.azure.com/xping-fixtures/Other/_git/web/more", "ContextFixtures")]
    [InlineData("not a url", "ContextFixtures")]
    [InlineData(null, "ContextFixtures")]
    public void OnlyARepoUriInTheCollectionNamesItsProject(string? repository, string project) =>
        Assert.Equal(
            "xping-fixtures/" + project + "/context-fixtures",
            _adapter.ReadContext(Fixture("ci-default").With(("BUILD_REPOSITORY_URI", repository))).Context.Repository);

    [Theory]
    [InlineData("https://acme.visualstudio.com/", "https://acme.visualstudio.com/DefaultCollection/Online%20Shop/_git/web", "Online Shop")]
    [InlineData("https://acme.visualstudio.com/DefaultCollection/", "https://acme.visualstudio.com/Online%20Shop/_git/web", "Online Shop")]
    [InlineData("https://acme.visualstudio.com/", "https://acme@dev.azure.com/acme/Online%20Shop/_git/web", "Online Shop")]
    [InlineData("https://dev.azure.com/acme/", "https://ACME.visualstudio.com/Online%20Shop/_git/web", "Online Shop")]
    [InlineData("https://dev.azure.com/acme/", "https://acme.visualstudio.com/DefaultCollection/_git/web", "web")]
    [InlineData("https://dev.azure.com/acme/", "https://contoso.visualstudio.com/Online%20Shop/_git/web", "Pipelines")]
    [InlineData("https://acme.visualstudio.com/", "https://dev.azure.com/contoso/Online%20Shop/_git/web", "Pipelines")]
    [InlineData("https://acme.visualstudio.com/", "https://acme.visualstudio.com.example.com/Online%20Shop/_git/web", "Pipelines")]
    [InlineData("https://acme.visualstudio.com/", "http://acme.visualstudio.com/Online%20Shop/_git/web", "Pipelines")]
    [InlineData("https://tfs.example.com/tfs/acme/", "https://dev.azure.com/acme/Online%20Shop/_git/web", "Pipelines")]
    public void EveryAddressOfTheOrganizationNamesTheProject(string collection, string repository, string project) =>
        Assert.Equal(
            "acme/" + project + "/web",
            _adapter.ReadContext(Fixture("ci-default").With(
                ("SYSTEM_COLLECTIONURI", collection),
                ("SYSTEM_TEAMPROJECT", "Pipelines"),
                ("BUILD_REPOSITORY_NAME", "web"),
                ("BUILD_REPOSITORY_URI", repository))).Context.Repository);

    [Fact]
    public void AMalformedCollectionUriIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("pr").With(("SYSTEM_COLLECTIONURI", "dev.azure.com/acme")));

        Assert.Null(read.Context.ServerUrl);
        Assert.Null(read.Context.Repository);
        AssertIncomplete(read, "SYSTEM_COLLECTIONURI");
    }

    [Theory]
    [InlineData("GitHub")]
    [InlineData("GitHubEnterprise")]
    public void AGitHubRepoTakesThePullRequestNumber(string repositoryProvider)
    {
        ProviderContext context = _adapter.ReadContext(
            Fixture("github-repo-pr").With(("BUILD_REPOSITORY_PROVIDER", repositoryProvider))).Context;

        Assert.Equal(1, context.PullRequest!.Number);
        Assert.Equal(("main", "feature/login"), (context.PullRequest.BaseBranch, context.PullRequest.HeadBranch));
    }

    [Fact]
    public void AGitHubRepoIsNotOnTheProvider()
    {
        ProviderContext context = Read("github-repo-pr").Context with { Tokens = new TokenPresence(Api: true, HistoryWriter: true) };

        Assert.False(context.RepositoryOnProvider);
        Assert.Equal("xping-fixtures/ContextFixtures/fixtures-owner/context-fixtures-gh", context.Repository);

        ProviderCapabilities capabilities = ProviderCapabilities.From(context, NoProviderApi.Instance);
        Assert.Equal(CapabilityReason.UnsupportedRepository, capabilities.Comment.Reason);
        Assert.Equal(CapabilityReason.UnsupportedRepository, capabilities.ApiLookups.Reason);
    }

    [Fact]
    public void AMissingRepositoryProviderIsXPD020AndStaysOnTheProvider()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("ci-default").With(("BUILD_REPOSITORY_PROVIDER", null)));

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
        ProviderContextRead read = _adapter.ReadContext(Fixture("ci-default").With(("BUILD_SOURCEBRANCH", null)));

        Assert.Null(read.Context.Branch);
        AssertIncomplete(read, "BUILD_SOURCEBRANCH");
    }

    [Fact]
    public void AMalformedJobIdIsXPD020()
    {
        ProviderContextRead read = _adapter.ReadContext(Fixture("ci-default").With(("SYSTEM_JOBID", "job-1")));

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
