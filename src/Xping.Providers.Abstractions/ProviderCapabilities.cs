// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers;

/// <summary>
/// What Xping will try in this run (§5), each with the reason when it won't. Says nothing about the
/// token's scopes: those can't be read without a call.
/// </summary>
/// <param name="Comment">Posting the PR comment.</param>
/// <param name="Summary">Writing the CI summary.</param>
/// <param name="HistoryWrite">Writing the history branch.</param>
/// <param name="ApiLookups">Filling fields from the provider API (§6).</param>
public sealed record ProviderCapabilities(Capability Comment, Capability Summary, Capability HistoryWrite, Capability ApiLookups)
{
    /// <summary>What a context has before <see cref="From"/> runs: nothing is available.</summary>
    public static ProviderCapabilities NotDerived { get; } = new(
        Capability.Unavailable(CapabilityReason.NotSupported),
        Capability.Unavailable(CapabilityReason.NotSupported),
        Capability.Unavailable(CapabilityReason.NotSupported),
        Capability.Unavailable(CapabilityReason.NotSupported));

    /// <summary>Derives the capabilities of a context (§5).</summary>
    /// <param name="context">The context.</param>
    /// <param name="api">The provider API the adapter created for it.</param>
    /// <returns>The capabilities.</returns>
    public static ProviderCapabilities From(ProviderContext context, IProviderApi api)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(api);

        return new ProviderCapabilities(
            CommentOf(context),
            Capability.Available,
            HistoryWriteOf(context),
            ApiLookupsOf(context, api));
    }

    private static Capability CommentOf(ProviderContext context)
    {
        if (context.PullRequest is null)
            return Capability.Unavailable(CapabilityReason.NotAPullRequest);
        if (!context.RepositoryOnProvider)
            return Capability.Unavailable(CapabilityReason.UnsupportedRepository);

        // A workflow_run never runs PR code and holds the base repository's token: forks are what it is for.
        if (context.Event != RunEvent.WorkflowRun)
        {
            if (context.PullRequest.IsFork is true)
                return Capability.Unavailable(CapabilityReason.ForkPullRequest);
            if (context.PullRequest.IsFork is null)
                return Capability.Unavailable(CapabilityReason.ForkUnknown);
        }

        if (!context.Tokens.Api)
            return Capability.Unavailable(CapabilityReason.NoToken);
        if (context.ServerUrl is null || context.ApiUrl is null)
            return Capability.Unavailable(CapabilityReason.UnsupportedRepository);

        return Capability.Available;
    }

    // Never falls back to the API token (Q7).
    private static Capability HistoryWriteOf(ProviderContext context)
    {
        if (!context.RepositoryOnProvider)
            return Capability.Unavailable(CapabilityReason.UnsupportedRepository);

        return context.IsDefaultBranchRun switch
        {
            false => Capability.Unavailable(CapabilityReason.NotDefaultBranch),
            null => Capability.Unavailable(CapabilityReason.DefaultBranchUnknown),
            true when !context.Tokens.HistoryWriter => Capability.Unavailable(CapabilityReason.NoToken),
            true => Capability.Available,
        };
    }

    private static Capability ApiLookupsOf(ProviderContext context, IProviderApi api)
    {
        if (!context.RepositoryOnProvider)
            return Capability.Unavailable(CapabilityReason.UnsupportedRepository);

        // Everything Xping reads on GitLab is in the environment (§6).
        if (context.Provider == SessionCiProvider.GitLab)
            return Capability.Unavailable(CapabilityReason.NotNeeded);
        if (!api.IsSupported)
            return Capability.Unavailable(CapabilityReason.NotSupported);
        if (!context.Tokens.Api)
            return Capability.Unavailable(CapabilityReason.NoToken);
        if (context.ApiUrl is null)
            return Capability.Unavailable(CapabilityReason.UnsupportedRepository);

        return Capability.Available;
    }
}

/// <summary>Whether Xping will try one thing, and why not when it won't.</summary>
/// <param name="IsAvailable">Whether it will be tried.</param>
/// <param name="Reason">Why not; <see cref="CapabilityReason.Available"/> when it will.</param>
public sealed record Capability(bool IsAvailable, CapabilityReason Reason)
{
    /// <summary>It will be tried.</summary>
    public static Capability Available { get; } = new(IsAvailable: true, CapabilityReason.Available);

    /// <summary>It won't be tried.</summary>
    /// <param name="reason">Why not.</param>
    /// <returns>The capability.</returns>
    public static Capability Unavailable(CapabilityReason reason) => new(IsAvailable: false, reason);
}

/// <summary>Why a capability is off (§5). The reason picks the wording of Spec 038's note.</summary>
public enum CapabilityReason
{
    /// <summary>It is on.</summary>
    Available,

    /// <summary>The credential it needs is not set.</summary>
    NoToken,

    /// <summary>The pull request comes from a fork.</summary>
    ForkPullRequest,

    /// <summary>Whether the pull request comes from a fork is unknown; treated like a fork.</summary>
    ForkUnknown,

    /// <summary>The run has no pull request.</summary>
    NotAPullRequest,

    /// <summary>The run is not on the default branch, or its event never writes history.</summary>
    NotDefaultBranch,

    /// <summary>The branch or the default branch is unknown.</summary>
    DefaultBranchUnknown,

    /// <summary>The repository is not on the provider, or its server or API URL is unknown.</summary>
    UnsupportedRepository,

    /// <summary>Nothing needs it on this provider.</summary>
    NotNeeded,

    /// <summary>This Xping doesn't do it for this provider yet.</summary>
    NotSupported,
}
