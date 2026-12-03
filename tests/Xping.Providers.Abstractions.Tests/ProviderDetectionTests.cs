// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.Abstractions.Tests;

public sealed class ProviderDetectionTests
{
    private readonly FakeProviderAdapter _github = new(SessionCiProvider.GitHub);
    private readonly FakeProviderAdapter _gitlab = new(SessionCiProvider.GitLab);
    private readonly FakeProviderAdapter _azure = new(SessionCiProvider.AzureDevOps);

    private ICiProviderAdapter[] Adapters => [_github, _gitlab, _azure];

    [Fact]
    public void ExactlyOneActiveAdapterIsChosen()
    {
        ProviderDetectionResult result = ProviderDetection.Detect(new FakeEnvironment((_gitlab.MarkerVariable, "true")), Adapters, ProviderChoice.Auto);

        Assert.Same(_gitlab, result.Adapter);
        Assert.Equal(SessionCiProvider.GitLab, result.Context!.Provider);
        Assert.Empty(result.Diagnostics);
        Assert.False(result.IsAmbiguous);
    }

    [Fact]
    public void NoActiveAdapterMeansLocal()
    {
        ProviderDetectionResult result = ProviderDetection.Detect(new FakeEnvironment(), Adapters, ProviderChoice.Auto);

        Assert.Null(result.Adapter);
        Assert.Null(result.Context);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void TwoActiveAdaptersAreXPD019()
    {
        FakeEnvironment env = new((_github.MarkerVariable, "true"), (_azure.MarkerVariable, "true"));

        ProviderDetectionResult result = ProviderDetection.Detect(env, Adapters, ProviderChoice.Auto);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.ProviderAmbiguous, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("several CI providers detected (GitHub, Azure DevOps); pass --provider", diagnostic.Message);
        Assert.True(result.IsAmbiguous);
        Assert.Null(result.Context);
        Assert.Equal(0, _github.Reads + _azure.Reads);
    }

    [Fact]
    public void AForcedProviderSkipsTheMarker()
    {
        // A container that passes only some variables: the marker is missing, another one is set.
        ProviderDetectionResult result = ProviderDetection.Detect(new FakeEnvironment((_github.MarkerVariable, "true")), Adapters, ProviderChoice.AzureDevOps);

        Assert.Same(_azure, result.Adapter);
        Assert.Equal(SessionCiProvider.AzureDevOps, result.Context!.Provider);
    }

    [Fact]
    public void NoneForcesLocal()
    {
        ProviderDetectionResult result = ProviderDetection.Detect(new FakeEnvironment((_github.MarkerVariable, "true")), Adapters, ProviderChoice.None);

        Assert.Null(result.Adapter);
        Assert.Null(result.Context);
        Assert.Equal(0, _github.Reads);
    }

    [Fact]
    public void AMissingServerUrlIsXPD020NotLocal()
    {
        Diagnostic incomplete = DiagnosticCodes.Create(DiagnosticCodes.ProviderContextIncomplete, "missing: GITHUB_SERVER_URL");
        FakeProviderAdapter github = new(SessionCiProvider.GitHub) { Diagnostics = [incomplete] };

        ProviderDetectionResult result = ProviderDetection.Detect(new FakeEnvironment((github.MarkerVariable, "true")), [github], ProviderChoice.Auto);

        Assert.NotNull(result.Context);
        Assert.Null(result.Context.ServerUrl);
        Assert.Equal([incomplete], result.Diagnostics);
        Assert.Equal(DiagnosticSeverity.Warning, incomplete.Severity);
        Assert.False(result.IsAmbiguous);
    }

    [Fact]
    public void ANamedProviderWithoutAnAdapterIsABug() =>
        Assert.Throws<ArgumentException>(() => ProviderDetection.Detect(new FakeEnvironment(), [_github], ProviderChoice.GitLab));
}
