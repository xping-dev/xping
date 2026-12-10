// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Check;

/// <summary>
/// <c>check</c>'s XPD053 notes (Spec 038 §5.2): at most one for <see cref="ProviderCapabilities.Comment"/>
/// and one for <see cref="ProviderCapabilities.ApiLookups"/>, and only for reasons a user can act on
/// or should know. Info: a missing token is the normal state of fork PRs.
/// </summary>
internal static class CapabilityNotes
{
    /// <summary>The notes for a context as completed by the lookups (§4.2).</summary>
    /// <param name="context">The context, its capabilities derived after the lookups.</param>
    /// <param name="noComment"><c>--no-comment</c>: the comment isn't wanted, so its absence isn't noted.</param>
    /// <returns>Zero, one or two XPD053 notes: the comment's first.</returns>
    public static IReadOnlyList<Diagnostic> For(ProviderContext context, bool noComment)
    {
        ArgumentNullException.ThrowIfNull(context);
        List<Diagnostic> notes = [];
        string token = TokenName(context.Provider);

        Capability comment = context.Capabilities.Comment;
        if (!noComment && !comment.IsAvailable && CommentText(comment.Reason, token) is { } commentText)
            notes.Add(DiagnosticCodes.Create(DiagnosticCodes.CapabilityUnavailable, commentText));

        Capability lookups = context.Capabilities.ApiLookups;
        if (!lookups.IsAvailable && Missing(context) is { } missing && LookupReason(lookups.Reason, token) is { } why)
            notes.Add(DiagnosticCodes.Create(DiagnosticCodes.CapabilityUnavailable, $"{missing} not read: {why}."));

        return notes;
    }

    /// <summary>The variable that holds the provider's API token (Spec 008 §4).</summary>
    /// <param name="provider">The provider.</param>
    /// <returns>Its name.</returns>
    public static string TokenName(SessionCiProvider provider) => provider switch
    {
        SessionCiProvider.GitHub => "GITHUB_TOKEN",
        SessionCiProvider.GitLab => "XPING_GITLAB_TOKEN",
        SessionCiProvider.AzureDevOps => "SYSTEM_ACCESSTOKEN",
        _ => "the provider API token",
    };

    // NotAPullRequest: nothing to comment on. NotSupported and NotNeeded: nothing to do (Spec 008 §5).
    private static string? CommentText(CapabilityReason reason, string token) => reason switch
    {
        CapabilityReason.NoToken => $"No PR comment: {token} is not set; the CI summary has the report.",
        CapabilityReason.ForkPullRequest =>
            "No PR comment from this job: it doesn't comment on pull requests from forks; the CI summary has the report.",
        CapabilityReason.ForkUnknown =>
            "No PR comment: Xping can't tell whether this pull request is from a fork, so it gets the CI summary only.",
        CapabilityReason.UnsupportedRepository => "No PR comment: comments aren't supported for this repository host.",
        _ => null,
    };

    private static string? LookupReason(CapabilityReason reason, string token) => reason switch
    {
        CapabilityReason.NoToken => $"{token} is not set",
        CapabilityReason.UnsupportedRepository => "the provider API isn't supported for this repository host",
        _ => null,
    };

    // The fields check needs (§4.2): the default branch always, the PR text on a pull request. A PR
    // whose title is set was read from the environment or event; its description may be empty.
    private static string? Missing(ProviderContext context)
    {
        bool text = context.PullRequest is { Title: null };
        bool branch = context.DefaultBranch is null;
        return (text, branch) switch
        {
            (true, true) => "PR title, description and default branch",
            (true, false) => "PR title and description",
            (false, true) => "Default branch",
            _ => null,
        };
    }
}
