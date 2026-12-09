// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Time.Testing;
using Xping.Core.Runs;
using Xping.Providers.AzureDevOps;
using Xping.Providers.Backfill;
using Xping.Providers.GitHub;
using Xping.Providers.GitLab;

namespace Xping.Providers.Abstractions.Tests.Backfill;

public sealed class BackfillSourceContractTests
{
    public static TheoryData<string> Adapters => ["github", "gitlab", "azure"];

    [Theory]
    [MemberData(nameof(Adapters))]
    public void EveryAdapterReportsItsSourceNotBuilt(string name)
    {
        ICiProviderAdapter adapter = name switch
        {
            "github" => new GitHubAdapter(),
            "gitlab" => new GitLabAdapter(),
            _ => new AzureDevOpsAdapter(),
        };
        using var http = new HttpClient();
        var context = new ProviderContext { Provider = adapter.Provider, Event = RunEvent.Manual };

        BackfillSourceResult result = adapter.CreateBackfillSource(
            context, ProviderSecrets.None, http, new FakeTimeProvider(), BackfillSourceOptions.None);

        Assert.Null(result.Source);
        Assert.Equal(BackfillUnavailableReason.NotBuilt, result.Reason);
    }

    [Fact]
    public void OptionsAreEmptyOnlyWithoutRulesOrWorkflows()
    {
        Assert.True(BackfillSourceOptions.None.IsEmpty);
        Assert.False(new BackfillSourceOptions([new BackfillArtifactRule("xping-results", null, null, null)], []).IsEmpty);
        Assert.False(new BackfillSourceOptions([], ["ci.yml"]).IsEmpty);
    }

    [Fact]
    public void AnUnavailableResultNeedsAReason() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BackfillSourceResult.Unavailable(BackfillUnavailableReason.Available));

    [Fact]
    public void TheStandardConstructorsMeanUnreachable()
    {
        Assert.Equal(BackfillSourceFailure.Unreachable, new BackfillSourceException().Failure);
        Assert.Equal(BackfillSourceFailure.Unreachable, new BackfillSourceException("down").Failure);
        Assert.Equal(BackfillSourceFailure.Unreachable, new BackfillSourceException("down", new IOException()).Failure);

        DateTimeOffset reset = DateTimeOffset.UnixEpoch.AddHours(1);
        var limited = new BackfillSourceException(BackfillSourceFailure.RateLimited, "limited", reset);
        Assert.Equal(BackfillSourceFailure.RateLimited, limited.Failure);
        Assert.Equal(reset, limited.RetryAt);
    }
}
