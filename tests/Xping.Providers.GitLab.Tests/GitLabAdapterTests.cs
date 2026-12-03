// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitLab.Tests;

// TODO(spec 008 phase 2): the §13 reader tests over samples/providers/gitlab.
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
        Assert.Equal(RunEvent.Other, read.Context.Event);
        Assert.Empty(read.Diagnostics);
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

    [Fact]
    public void ItNeverLooksAnythingUp()
    {
        using var http = new HttpClient();

        Assert.Same(NoProviderApi.Instance, _adapter.CreateApi(_adapter.ReadContext(new FakeEnvironment()).Context, ProviderSecrets.None, http));
    }
}
