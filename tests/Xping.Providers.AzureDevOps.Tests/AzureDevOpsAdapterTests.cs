// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.AzureDevOps.Tests;

// TODO(spec 008 phase 2): the §13 reader tests over samples/providers/azure-devops.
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
        Assert.Equal(RunEvent.Other, read.Context.Event);
        Assert.Empty(read.Diagnostics);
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

    [Fact]
    public void ItHasNoLookupsYet()
    {
        using var http = new HttpClient();

        Assert.Same(NoProviderApi.Instance, _adapter.CreateApi(_adapter.ReadContext(new FakeEnvironment()).Context, ProviderSecrets.None, http));
    }
}
