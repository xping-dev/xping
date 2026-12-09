// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Check;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.Check;

/// <summary>The XPD053 notes (Spec 038 §5.2).</summary>
public sealed class CapabilityNotesTests
{
    private static readonly PullRequestRef Pr = new() { Number = 3, BaseBranch = "main", Title = "Fix", IsFork = false };

    private static ProviderContext Context(
        SessionCiProvider provider = SessionCiProvider.GitHub,
        Capability? comment = null,
        Capability? lookups = null,
        PullRequestRef? pullRequest = null,
        string? defaultBranch = "main") => new()
        {
            Provider = provider,
            Event = RunEvent.PullRequest,
            PullRequest = pullRequest ?? Pr,
            DefaultBranch = defaultBranch,
            Capabilities = new ProviderCapabilities(
                comment ?? Capability.Available,
                Capability.Available,
                Capability.Unavailable(CapabilityReason.NotDefaultBranch),
                lookups ?? Capability.Available),
        };

    private static string[] Messages(ProviderContext context, bool noComment = false) =>
        [.. CapabilityNotes.For(context, noComment).Select(note => note.Message)];

    [Theory]
    [InlineData(CapabilityReason.NoToken, "No PR comment: GITHUB_TOKEN is not set; the CI summary has the report.")]
    [InlineData(
        CapabilityReason.ForkPullRequest,
        "No PR comment from this job: it doesn't comment on pull requests from forks; the CI summary has the report.")]
    [InlineData(
        CapabilityReason.ForkUnknown,
        "No PR comment: Xping can't tell whether this pull request is from a fork, so it gets the CI summary only.")]
    [InlineData(CapabilityReason.UnsupportedRepository, "No PR comment: comments aren't supported for this repository host.")]
    public void CapabilityNotesFollowTheReason(CapabilityReason reason, string message)
    {
        Diagnostic note = Assert.Single(CapabilityNotes.For(Context(comment: Capability.Unavailable(reason)), noComment: false));

        Assert.Equal(DiagnosticCodes.CapabilityUnavailable, note.Code);
        Assert.Equal(DiagnosticSeverity.Info, note.Severity);
        Assert.Equal(message, note.Message);
    }

    [Theory]
    [InlineData(CapabilityReason.NotAPullRequest)]
    [InlineData(CapabilityReason.NotSupported)]
    [InlineData(CapabilityReason.NotNeeded)]
    public void NoNoteForAReasonTheUserCantActOn(CapabilityReason reason)
    {
        ProviderContext context = Context(
            comment: Capability.Unavailable(reason), lookups: Capability.Unavailable(reason), pullRequest: Pr with { Title = null }, defaultBranch: null);

        Assert.Empty(Messages(context));
    }

    [Fact]
    public void NoCommentGivesNoCommentNote() =>
        Assert.Empty(Messages(Context(comment: Capability.Unavailable(CapabilityReason.NoToken)), noComment: true));

    [Theory]
    [InlineData(SessionCiProvider.GitHub, "GITHUB_TOKEN")]
    [InlineData(SessionCiProvider.GitLab, "XPING_GITLAB_TOKEN")]
    [InlineData(SessionCiProvider.AzureDevOps, "SYSTEM_ACCESSTOKEN")]
    public void TheTokenIsTheProvidersApiVariable(SessionCiProvider provider, string token) =>
        Assert.Equal(
            [$"No PR comment: {token} is not set; the CI summary has the report."],
            Messages(Context(provider, comment: Capability.Unavailable(CapabilityReason.NoToken))));

    [Fact]
    public void TheLookupNoteNamesWhatIsMissing()
    {
        Capability noToken = Capability.Unavailable(CapabilityReason.NoToken);
        const SessionCiProvider azure = SessionCiProvider.AzureDevOps;

        Assert.Equal(
            ["PR title and description not read: SYSTEM_ACCESSTOKEN is not set."],
            Messages(Context(azure, lookups: noToken, pullRequest: Pr with { Title = null })));
        Assert.Equal(
            ["Default branch not read: SYSTEM_ACCESSTOKEN is not set."],
            Messages(Context(azure, lookups: noToken, defaultBranch: null)));
        Assert.Equal(
            ["PR title, description and default branch not read: SYSTEM_ACCESSTOKEN is not set."],
            Messages(Context(azure, lookups: noToken, pullRequest: Pr with { Title = null }, defaultBranch: null)));
        Assert.Equal(
            ["Default branch not read: the provider API isn't supported for this repository host."],
            Messages(Context(azure, lookups: Capability.Unavailable(CapabilityReason.UnsupportedRepository), defaultBranch: null)));
    }

    [Fact]
    public void NoLookupNoteWhenNothingIsMissing() =>
        Assert.Empty(Messages(Context(lookups: Capability.Unavailable(CapabilityReason.NoToken))));

    [Fact]
    public void BothCapabilitiesGiveOneNoteEachCommentFirst()
    {
        Capability noToken = Capability.Unavailable(CapabilityReason.NoToken);

        string[] messages = Messages(Context(SessionCiProvider.AzureDevOps, comment: noToken, lookups: noToken, defaultBranch: null));

        Assert.Equal(
            [
                "No PR comment: SYSTEM_ACCESSTOKEN is not set; the CI summary has the report.",
                "Default branch not read: SYSTEM_ACCESSTOKEN is not set.",
            ],
            messages);
    }
}
