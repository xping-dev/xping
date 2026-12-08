// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitLab.Tests;

public sealed class GitLabAdapterTests
{
    private readonly GitLabAdapter _adapter = new();

    [Fact]
    public void HandlesItsOwnProvider() => Assert.Equal(SessionCiProvider.GitLab, _adapter.Provider);

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public void ItIsActiveOnItsMarkerOnly(string? value, bool active)
    {
        FakeEnvironment env = value is null ? new() : new(("GITLAB_CI", value));

        Assert.Equal(active, _adapter.IsActive(env));
    }

    [Fact]
    public void TheContextNamesTheServerAndApi()
    {
        ProviderContextRead read = _adapter.ReadContext(new FakeEnvironment(
            ("CI_SERVER_URL", "https://gitlab.example"),
            ("CI_API_V4_URL", "https://gitlab.example/api/v4")));

        Assert.Equal(SessionCiProvider.GitLab, read.Context.Provider);
        Assert.Equal(new Uri("https://gitlab.example"), read.Context.ServerUrl);
        Assert.Equal(new Uri("https://gitlab.example/api/v4"), read.Context.ApiUrl);
    }

    [Fact]
    public void TheJobTokenOnlyReadsHistory()
    {
        ProviderSecrets secrets = _adapter.ReadSecrets(new FakeEnvironment(
            ("CI_JOB_TOKEN", "glcbt-job"),
            ("XPING_GITLAB_TOKEN", "glpat-api"),
            ("XPING_HISTORY_TOKEN", "glpat-writer")));

        Assert.Equal("glpat-api", secrets.Api!.Token);
        Assert.Equal("glpat-writer", secrets.HistoryWriter!.Token);
        Assert.Equal("glcbt-job", secrets.HistoryReader!.Token);
        Assert.Empty(secrets.RedactOnly);
    }

    [Fact]
    public void AForkPipelinesJobTokenIsOnlyRedacted()
    {
        ProviderSecrets secrets = _adapter.ReadSecrets(new FakeEnvironment(
            ("CI_JOB_TOKEN", "glcbt-fork"),
            ("CI_PROJECT_ID", "200"),
            ("CI_MERGE_REQUEST_PROJECT_ID", "100")));

        Assert.Null(secrets.HistoryReader);
        Assert.Null(secrets.Api);
        Assert.Equal(["glcbt-fork"], secrets.RedactOnly);
        Assert.Contains("glcbt-fork", secrets.All);
    }

    [Theory]
    [InlineData("https://gitlab.com", "group/sub/project", "https://gitlab.com/group/sub/project.git")]
    [InlineData("https://gitlab.example/gitlab/", "group/project", "https://gitlab.example/gitlab/group/project.git")]
    public void CloneUrlsPerProvider(string server, string repository, string expected)
    {
        ProviderContext context = new() { Provider = SessionCiProvider.GitLab, Event = Core.Runs.RunEvent.Push, ServerUrl = new Uri(server), Repository = repository };

        HistoryRemoteResult result = _adapter.HistoryRemote(context, ProviderSecrets.None);

        Assert.Equal(expected, result.Remote!.Url.AbsoluteUri);
        Assert.Equal(["ci.skip"], result.Remote.PushOptions);
    }

    [Fact]
    public void AMergeRequestPipelineReadsTheTargetProjectsHistory()
    {
        FakeEnvironment env = new(
            ("GITLAB_CI", "true"),
            ("CI_SERVER_URL", "https://gitlab.com"),
            ("CI_PIPELINE_SOURCE", "merge_request_event"),
            ("CI_PROJECT_PATH", "contributor/project"),
            ("CI_PROJECT_ID", "200"),
            ("CI_MERGE_REQUEST_PROJECT_PATH", "group/project"),
            ("CI_MERGE_REQUEST_PROJECT_ID", "100"),
            ("CI_MERGE_REQUEST_IID", "7"),
            ("CI_JOB_TOKEN", "glcbt-fork"));

        HistoryRemoteResult result = _adapter.HistoryRemote(_adapter.ReadContext(env).Context, _adapter.ReadSecrets(env));

        Assert.Equal("https://gitlab.com/group/project.git", result.Remote!.Url.AbsoluteUri);
    }

    [Fact]
    public void AGitLabForkPipelineReadsAnonymously()
    {
        FakeEnvironment env = new(
            ("CI_SERVER_URL", "https://gitlab.com"),
            ("CI_PROJECT_PATH", "group/project"),
            ("CI_JOB_TOKEN", "glcbt-fork"),
            ("CI_PROJECT_ID", "200"),
            ("CI_MERGE_REQUEST_PROJECT_ID", "100"));

        HistoryRemoteResult result = _adapter.HistoryRemote(_adapter.ReadContext(env).Context, _adapter.ReadSecrets(env));

        Assert.Null(result.Remote!.Read);
    }

    [Fact]
    public void AGitLabForkPipelineRunInTheParentReadsWithTheJobToken()
    {
        FakeEnvironment env = new(
            ("CI_SERVER_URL", "https://gitlab.com"),
            ("CI_PROJECT_PATH", "group/project"),
            ("CI_JOB_TOKEN", "glcbt-parent"),
            ("CI_PROJECT_ID", "100"),
            ("CI_MERGE_REQUEST_PROJECT_ID", "100"));

        HistoryRemoteResult result = _adapter.HistoryRemote(_adapter.ReadContext(env).Context, _adapter.ReadSecrets(env));

        Assert.Equal(Core.Git.GitCredential.Basic("gitlab-ci-token", "glcbt-parent").Header, result.Remote!.Read!.Header);
    }

    [Fact]
    public void ItNeverLooksAnythingUp()
    {
        using var http = new HttpClient();

        Assert.Same(NoProviderApi.Instance, _adapter.CreateApi(_adapter.ReadContext(new FakeEnvironment()).Context, ProviderSecrets.None, http));
    }
}
