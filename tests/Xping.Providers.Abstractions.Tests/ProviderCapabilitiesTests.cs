// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.Abstractions.Tests;

public sealed class ProviderCapabilitiesTests
{
    // Everything on: a same-repository PR on GitHub with both tokens and both URLs.
    private static readonly ProviderContext PullRequestRun = new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = RunEvent.PullRequest,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Branch = "feature",
        DefaultBranch = "main",
        PullRequest = new PullRequestRef { Number = 7, IsFork = false },
        Tokens = new TokenPresence(Api: true, HistoryWriter: true),
    };

    private static readonly ProviderContext DefaultBranchPush = PullRequestRun with
    {
        Event = RunEvent.Push,
        Branch = "main",
        PullRequest = null,
    };

    private static readonly Dictionary<string, (ProviderContext Context, IProviderApi? Api)> Cases = new(StringComparer.Ordinal)
    {
        ["pr"] = (PullRequestRun, null),
        ["pr, no PR"] = (PullRequestRun with { PullRequest = null }, null),
        ["pr, not on provider"] = (PullRequestRun with { RepositoryOnProvider = false }, null),
        ["pr, not on provider, no api token"] = (PullRequestRun with { RepositoryOnProvider = false, Tokens = new TokenPresence(Api: false, HistoryWriter: true) }, null),
        ["pr, not on provider, no PR"] = (PullRequestRun with { RepositoryOnProvider = false, PullRequest = null }, null),
        ["pr, fork"] = (PullRequestRun with { PullRequest = new PullRequestRef { Number = 7, IsFork = true } }, null),
        ["pr, fork, no token"] = (PullRequestRun with { PullRequest = new PullRequestRef { Number = 7, IsFork = true }, Tokens = TokenPresence.None }, null),
        ["pr, fork unknown"] = (PullRequestRun with { PullRequest = new PullRequestRef { Number = 7 } }, null),
        ["pr, no api token"] = (PullRequestRun with { Tokens = new TokenPresence(Api: false, HistoryWriter: true) }, null),
        ["pr, no server url"] = (PullRequestRun with { ServerUrl = null }, null),
        ["pr, no api url"] = (PullRequestRun with { ApiUrl = null }, null),
        ["push"] = (DefaultBranchPush, null),
        ["push, not on provider"] = (DefaultBranchPush with { RepositoryOnProvider = false, Branch = "feature" }, null),
        ["push, other branch"] = (DefaultBranchPush with { Branch = "feature" }, null),
        ["push, default unknown"] = (DefaultBranchPush with { DefaultBranch = null }, null),
        ["push, branch unknown"] = (DefaultBranchPush with { Branch = null }, null),
        ["push, no writer token"] = (DefaultBranchPush with { Tokens = new TokenPresence(Api: true, HistoryWriter: false) }, null),
        ["scheduled"] = (DefaultBranchPush with { Event = RunEvent.Scheduled }, null),
        ["manual"] = (DefaultBranchPush with { Event = RunEvent.Manual }, null),
        ["merge queue on main"] = (DefaultBranchPush with { Event = RunEvent.MergeQueue }, null),
        ["workflow run on main"] = (DefaultBranchPush with { Event = RunEvent.WorkflowRun }, null),
        ["other on main"] = (DefaultBranchPush with { Event = RunEvent.Other }, null),
        ["gitlab"] = (PullRequestRun with { Provider = SessionCiProvider.GitLab }, null),
        ["gitlab, not on provider"] = (PullRequestRun with { Provider = SessionCiProvider.GitLab, RepositoryOnProvider = false }, null),
        ["no lookups built"] = (PullRequestRun, NoProviderApi.Instance),
        ["no lookups built, no token"] = (PullRequestRun with { Tokens = TokenPresence.None }, NoProviderApi.Instance),
    };

    public static TheoryData<string, string, CapabilityReason> Table => new()
    {
        // Comment: NotAPullRequest; UnsupportedRepository off the provider; ForkPullRequest, ForkUnknown, NoToken, a missing URL.
        { "pr", "Comment", CapabilityReason.Available },
        { "pr, no PR", "Comment", CapabilityReason.NotAPullRequest },
        { "pr, not on provider, no PR", "Comment", CapabilityReason.NotAPullRequest },
        { "pr, not on provider", "Comment", CapabilityReason.UnsupportedRepository },
        { "pr, not on provider, no api token", "Comment", CapabilityReason.UnsupportedRepository },
        { "pr, fork", "Comment", CapabilityReason.ForkPullRequest },
        { "pr, fork, no token", "Comment", CapabilityReason.ForkPullRequest },
        { "pr, fork unknown", "Comment", CapabilityReason.ForkUnknown },
        { "pr, no api token", "Comment", CapabilityReason.NoToken },
        { "pr, no server url", "Comment", CapabilityReason.UnsupportedRepository },
        { "pr, no api url", "Comment", CapabilityReason.UnsupportedRepository },

        // Summary: always in CI.
        { "pr", "Summary", CapabilityReason.Available },
        { "pr, not on provider", "Summary", CapabilityReason.Available },
        { "push, no writer token", "Summary", CapabilityReason.Available },

        // HistoryWrite: UnsupportedRepository first; NotDefaultBranch, DefaultBranchUnknown, NoToken.
        { "push", "HistoryWrite", CapabilityReason.Available },
        { "scheduled", "HistoryWrite", CapabilityReason.Available },
        { "manual", "HistoryWrite", CapabilityReason.Available },
        { "push, not on provider", "HistoryWrite", CapabilityReason.UnsupportedRepository },
        { "pr", "HistoryWrite", CapabilityReason.NotDefaultBranch },
        { "push, other branch", "HistoryWrite", CapabilityReason.NotDefaultBranch },
        { "merge queue on main", "HistoryWrite", CapabilityReason.NotDefaultBranch },
        { "workflow run on main", "HistoryWrite", CapabilityReason.NotDefaultBranch },
        { "other on main", "HistoryWrite", CapabilityReason.NotDefaultBranch },
        { "push, default unknown", "HistoryWrite", CapabilityReason.DefaultBranchUnknown },
        { "push, branch unknown", "HistoryWrite", CapabilityReason.DefaultBranchUnknown },
        { "push, no writer token", "HistoryWrite", CapabilityReason.NoToken },

        // ApiLookups: UnsupportedRepository first; NotNeeded on GitLab, NotSupported, NoToken, a missing URL.
        { "pr", "ApiLookups", CapabilityReason.Available },
        { "pr, not on provider", "ApiLookups", CapabilityReason.UnsupportedRepository },
        { "pr, not on provider, no api token", "ApiLookups", CapabilityReason.UnsupportedRepository },
        { "gitlab", "ApiLookups", CapabilityReason.NotNeeded },
        { "gitlab, not on provider", "ApiLookups", CapabilityReason.UnsupportedRepository },
        { "no lookups built", "ApiLookups", CapabilityReason.NotSupported },
        { "no lookups built, no token", "ApiLookups", CapabilityReason.NotSupported },
        { "pr, no api token", "ApiLookups", CapabilityReason.NoToken },
        { "pr, no api url", "ApiLookups", CapabilityReason.UnsupportedRepository },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void CapabilitiesFollowTheTable(string @case, string capability, CapabilityReason reason)
    {
        (ProviderContext context, IProviderApi? api) = Cases[@case];

        Capability actual = Pick(ProviderCapabilities.From(context, api ?? new RecordingProviderApi()), capability);

        Assert.Equal(reason, actual.Reason);
        Assert.Equal(reason == CapabilityReason.Available, actual.IsAvailable);
    }

    [Fact]
    public void HistoryWriteNeverUsesTheApiToken()
    {
        ProviderContext context = DefaultBranchPush with { Tokens = new TokenPresence(Api: true, HistoryWriter: false) };

        Assert.Equal(CapabilityReason.NoToken, ProviderCapabilities.From(context, new RecordingProviderApi()).HistoryWrite.Reason);
    }

    [Fact]
    public void AnUnknownDefaultBranchNeverAllowsAWrite()
    {
        ProviderContext context = DefaultBranchPush with { DefaultBranch = null };

        Assert.Null(context.IsDefaultBranchRun);
        Assert.False(ProviderCapabilities.From(context, new RecordingProviderApi()).HistoryWrite.IsAvailable);
    }

    [Fact]
    public void AWorkflowRunCanCommentOnAForkPullRequest()
    {
        ProviderContext relay = PullRequestRun with
        {
            Event = RunEvent.WorkflowRun,
            PullRequest = new PullRequestRef { Number = 7, IsFork = true },
        };

        Assert.True(ProviderCapabilities.From(relay, new RecordingProviderApi()).Comment.IsAvailable);
        Assert.True(ProviderCapabilities.From(relay with { PullRequest = new PullRequestRef { Number = 7 } }, new RecordingProviderApi()).Comment.IsAvailable);
    }

    [Fact]
    public void AReadContextHasNoCapabilitiesUntilDerived()
    {
        ProviderCapabilities capabilities = PullRequestRun.Capabilities;

        Assert.Same(ProviderCapabilities.NotDerived, capabilities);
        Assert.False(capabilities.Comment.IsAvailable || capabilities.Summary.IsAvailable
            || capabilities.HistoryWrite.IsAvailable || capabilities.ApiLookups.IsAvailable);
    }

    private static Capability Pick(ProviderCapabilities capabilities, string name) => name switch
    {
        "Comment" => capabilities.Comment,
        "Summary" => capabilities.Summary,
        "HistoryWrite" => capabilities.HistoryWrite,
        "ApiLookups" => capabilities.ApiLookups,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };
}
