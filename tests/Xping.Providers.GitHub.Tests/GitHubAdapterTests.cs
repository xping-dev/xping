// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitHub.Tests;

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

    [Theory]
    [InlineData("https://github.com", "acme/widgets", "https://github.com/acme/widgets.git")]
    [InlineData("https://github.com/", "acme/widgets", "https://github.com/acme/widgets.git")]
    [InlineData("https://ghe.example/", "acme/my.repo", "https://ghe.example/acme/my.repo.git")]
    [InlineData("http://ghe.internal:8080", "acme/widgets", "http://ghe.internal:8080/acme/widgets.git")]
    public void CloneUrlsPerProvider(string server, string repository, string expected)
    {
        ProviderContext context = new() { Provider = SessionCiProvider.GitHub, Event = Core.Runs.RunEvent.Push, ServerUrl = new Uri(server), Repository = repository };

        HistoryRemoteResult result = _adapter.HistoryRemote(context, ProviderSecrets.None);

        Assert.Equal(expected, result.Remote!.Url.AbsoluteUri);
        Assert.Empty(result.Remote.PushOptions);
        Assert.Null(result.Remote.Read);
        Assert.Null(result.Remote.Write);
    }

    [Theory]
    [InlineData(null, "acme/widgets")]
    [InlineData("https://github.com", null)]
    [InlineData("https://github.com", "acme//widgets")]
    [InlineData("https://github.com", "acme/../widgets")]
    [InlineData("https://user@github.com", "acme/widgets")]
    public void AMissingOrUnusableServerOrRepositoryHasNoRemote(string? server, string? repository)
    {
        ProviderContext context = new()
        {
            Provider = SessionCiProvider.GitHub,
            Event = Core.Runs.RunEvent.Push,
            ServerUrl = server is null ? null : new Uri(server),
            Repository = repository,
        };

        HistoryRemoteResult result = _adapter.HistoryRemote(context, ProviderSecrets.None);

        Assert.Null(result.Remote);
        Assert.False(string.IsNullOrEmpty(result.UnavailableReason));
    }

    [Fact]
    public async Task ItsApiLooksThingsUpOnlyWithAToken()
    {
        ProviderContext context = _adapter.ReadContext(FakeEnvironment.Fixture("github", "push-default")).Context;
        using var http = new HttpClient();

        IProviderApi api = _adapter.CreateApi(context, ProviderSecrets.None, http);

        Assert.True(api.IsSupported);
        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetRunTimesAsync(TestContext.Current.CancellationToken)).Status);
    }
}
