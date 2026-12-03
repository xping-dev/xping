// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitHub.Tests;

// TODO(spec 008 phase 2): the §13 reader tests over samples/providers/github.
public sealed class GitHubAdapterTests
{
    private readonly GitHubAdapter _adapter = new();

    [Fact]
    public void HandlesItsOwnProvider() => Assert.Equal(SessionCiProvider.GitHub, _adapter.Provider);

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public void ItIsActiveOnItsMarkerOnly(string? value, bool active)
    {
        FakeEnvironment env = value is null ? new() : new(("GITHUB_ACTIONS", value));

        Assert.Equal(active, _adapter.IsActive(env));
    }

    [Fact]
    public void TheContextNamesTheServerAndApi()
    {
        ProviderContextRead read = _adapter.ReadContext(new FakeEnvironment(
            ("GITHUB_SERVER_URL", "https://github.com"),
            ("GITHUB_API_URL", "https://api.github.com")));

        Assert.Equal(SessionCiProvider.GitHub, read.Context.Provider);
        Assert.Equal(new Uri("https://github.com"), read.Context.ServerUrl);
        Assert.Equal(new Uri("https://api.github.com"), read.Context.ApiUrl);
        Assert.Equal(RunEvent.Other, read.Context.Event);
        Assert.Equal("1", read.Context.JobAttempt);
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public void TheJobTokenIsTheApiAndReaderTokenAndTheHistoryTokenIsTheWriter()
    {
        ProviderSecrets secrets = _adapter.ReadSecrets(new FakeEnvironment(
            ("GITHUB_TOKEN", "ghs_job"),
            ("XPING_HISTORY_TOKEN", "ghp_writer")));

        Assert.Equal("ghs_job", secrets.Api!.Token);
        Assert.Equal("ghs_job", secrets.HistoryReader!.Token);
        Assert.Equal("ghp_writer", secrets.HistoryWriter!.Token);
    }

    [Fact]
    public void TheWriterNeverFallsBackToTheJobToken() =>
        Assert.Null(_adapter.ReadSecrets(new FakeEnvironment(("GITHUB_TOKEN", "ghs_job"))).HistoryWriter);

    [Fact]
    public void ItHasNoLookupsYet()
    {
        ProviderContext context = _adapter.ReadContext(new FakeEnvironment()).Context;
        using var http = new HttpClient();

        Assert.Same(NoProviderApi.Instance, _adapter.CreateApi(context, ProviderSecrets.None, http));
    }
}
