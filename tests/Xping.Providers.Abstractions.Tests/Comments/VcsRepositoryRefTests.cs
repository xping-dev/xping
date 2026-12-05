// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Providers.Comments;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.Abstractions.Tests.Comments;

/// <summary>Owner and name from the context's repository, and addresses under the API URL (Spec 035 §10).</summary>
public sealed class VcsRepositoryRefTests
{
    [Theory]
    [InlineData(SessionCiProvider.GitHub, "acme/widgets", "acme", "widgets")]
    [InlineData(SessionCiProvider.GitLab, "group/sub/project", "group/sub", "project")]
    [InlineData(SessionCiProvider.GitLab, "group/project", "group", "project")]
    [InlineData(SessionCiProvider.AzureDevOps, "fabrikam/Shop/web", "Shop", "web")]
    public void TheRepositoryIsSplitTheProvidersWay(SessionCiProvider provider, string repository, string owner, string name)
    {
        VcsRepositoryRef? repo = VcsRepositoryRef.For(Context(provider, repository));

        Assert.NotNull(repo);
        Assert.Equal(owner, repo.Owner);
        Assert.Equal(name, repo.Name);
        Assert.Null(repo.ExternalRepositoryId);
    }

    [Theory]
    [InlineData(SessionCiProvider.GitHub, "acme")]
    [InlineData(SessionCiProvider.GitHub, "acme/widgets/extra")]
    [InlineData(SessionCiProvider.GitLab, "project")]
    [InlineData(SessionCiProvider.AzureDevOps, "fabrikam/web")]
    [InlineData(SessionCiProvider.GitHub, "acme//widgets")]
    public void AMisshapenRepositoryHasNone(SessionCiProvider provider, string repository) =>
        Assert.Null(VcsRepositoryRef.For(Context(provider, repository)));

    [Fact]
    public void NoApiUrlMeansNoRepository() =>
        Assert.Null(VcsRepositoryRef.For(Context(SessionCiProvider.GitHub, "acme/widgets") with { ApiUrl = null }));

    [Theory]
    [InlineData("https://api.github.com", "https://api.github.com/user")]
    [InlineData("https://ghes.example/api/v3", "https://ghes.example/api/v3/user")]
    [InlineData("https://ghes.example/api/v3/", "https://ghes.example/api/v3/user")]
    public void AddressesKeepTheApiUrlsPath(string apiRoot, string expected)
    {
        var repo = new VcsRepositoryRef(SessionCiProvider.GitHub, new Uri(apiRoot), "acme", "widgets", null);

        Assert.Equal(expected, repo.Address("user").AbsoluteUri);
    }

    [Fact]
    public void AnEscapedSlashStaysEscaped()
    {
        var repo = new VcsRepositoryRef(SessionCiProvider.GitLab, new Uri("https://gitlab.example/api/v4"), "a/b", "c", null);

        Assert.Equal("/api/v4/projects/a%2Fb%2Fc", repo.Address("projects/" + Uri.EscapeDataString("a/b/c")).AbsolutePath);
    }

    private static ProviderContext Context(SessionCiProvider provider, string repository) => new()
    {
        Provider = provider,
        Event = RunEvent.PullRequest,
        ApiUrl = new Uri("https://api.example"),
        Repository = repository,
    };
}
