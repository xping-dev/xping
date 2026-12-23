// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.AzureDevOps.Tests;

public sealed class AzureDevOpsAdapterTests
{
    private readonly AzureDevOpsAdapter _adapter = new();

    [Fact]
    public void HandlesItsOwnProvider() => Assert.Equal(SessionCiProvider.AzureDevOps, _adapter.Provider);

    [Theory]
    [InlineData("True", true)]
    [InlineData("true", true)]
    [InlineData("False", false)]
    [InlineData(null, false)]
    public void ItIsActiveOnItsMarkerOnly(string? value, bool active)
    {
        FakeEnvironment env = value is null ? new() : new(("TF_BUILD", value));

        Assert.Equal(active, _adapter.IsActive(env));
    }

    [Fact]
    public void TheCollectionUriIsTheServerAndTheApi()
    {
        ProviderContextRead read = _adapter.ReadContext(new FakeEnvironment(("SYSTEM_COLLECTIONURI", "https://dev.azure.com/acme/")));

        Assert.Equal(SessionCiProvider.AzureDevOps, read.Context.Provider);
        Assert.Equal(new Uri("https://dev.azure.com/acme/"), read.Context.ServerUrl);
        Assert.Equal(read.Context.ServerUrl, read.Context.ApiUrl);
    }

    [Fact]
    public void TheAccessTokenIsTheApiAndReaderToken()
    {
        ProviderSecrets secrets = _adapter.ReadSecrets(new FakeEnvironment(
            ("SYSTEM_ACCESSTOKEN", "job-token"),
            ("XPING_HISTORY_TOKEN", "writer-token")));

        Assert.Equal("job-token", secrets.Api!.Token);
        Assert.Equal("job-token", secrets.HistoryReader!.Token);
        Assert.Equal("writer-token", secrets.HistoryWriter!.Token);
    }

    [Theory]
    [InlineData("https://dev.azure.com/acme/", "acme/Fabrikam/widgets", "https://dev.azure.com/acme/Fabrikam/_git/widgets")]
    [InlineData("https://dev.azure.com/acme", "acme/Fabrikam/widgets", "https://dev.azure.com/acme/Fabrikam/_git/widgets")]
    [InlineData("https://dev.azure.com/acme/", "acme/My Project/my repo", "https://dev.azure.com/acme/My%20Project/_git/my%20repo")]
    [InlineData("https://dev.azure.com/acme/", "acme/Projekt Ü/Rätsel", "https://dev.azure.com/acme/Projekt%20%C3%9C/_git/R%C3%A4tsel")]
    [InlineData("https://tfs.example/tfs/DefaultCollection/", "DefaultCollection/P/r", "https://tfs.example/tfs/DefaultCollection/P/_git/r")]
    public void CloneUrlsPerProvider(string server, string repository, string expected)
    {
        HistoryRemoteResult result = _adapter.HistoryRemote(Context(server, repository), ProviderSecrets.None);

        Assert.Equal(expected, result.Remote!.Url.AbsoluteUri);
        Assert.Empty(result.Remote.PushOptions);
    }

    [Theory]
    [InlineData("acme/widgets")]
    [InlineData("acme/project/sub/widgets")]
    [InlineData("/Fabrikam/widgets")]
    [InlineData("./Fabrikam/widgets")]
    [InlineData("../Fabrikam/widgets")]
    [InlineData("acme//widgets")]
    [InlineData("acme/Fabrikam/..")]
    public void ARepositoryThatIsNotOrgProjectRepoHasNoRemote(string repository)
    {
        HistoryRemoteResult result = _adapter.HistoryRemote(Context("https://dev.azure.com/acme/", repository), ProviderSecrets.None);

        Assert.Null(result.Remote);
        Assert.Contains(repository, result.UnavailableReason, StringComparison.Ordinal);
    }

    [Fact]
    public void AzureDevOpsBuildingAGitHubRepoHasNoRemote()
    {
        ProviderContext context = Context("https://dev.azure.com/acme/", "acme/Fabrikam/widgets") with { RepositoryOnProvider = false };

        HistoryRemoteResult result = _adapter.HistoryRemote(context, ProviderSecrets.None);

        Assert.Null(result.Remote);
        Assert.NotNull(result.UnavailableReason);
    }

    [Theory]
    [InlineData("eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ4In0.c2lnbmF0dXJl", true)]
    [InlineData("eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ4In0", false)]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789abcdefghijklmnop", false)]
    [InlineData("eyJ.a+b.c", false)]
    public void AJwtIsTold(string token, bool jwt) => Assert.Equal(jwt, AzureDevOpsAdapter.IsJwt(token));

    private static ProviderContext Context(string server, string repository) => new()
    {
        Provider = SessionCiProvider.AzureDevOps,
        Event = Core.Runs.RunEvent.Push,
        ServerUrl = new Uri(server),
        Repository = repository,
    };

    [Fact]
    public void AGitHubRepoGetsNoProviderApi()
    {
        using var http = new HttpClient();
        ProviderContext here = _adapter.ReadContext(FakeEnvironment.Fixture("azure-devops", "pr")).Context;
        ProviderContext elsewhere = _adapter.ReadContext(FakeEnvironment.Fixture("azure-devops", "github-repo-pr")).Context;

        Assert.True(_adapter.CreateApi(here, ProviderSecrets.None, http).IsSupported);
        Assert.Same(NoProviderApi.Instance, _adapter.CreateApi(elsewhere, ProviderSecrets.None, http));
    }
}
