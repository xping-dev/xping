// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Reporters;
using Xping.Reporters.Comment;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Comments;

/// <summary>
/// The PR/MR comment side reporter (Spec 035 §3, §9). Where to post comes from the provider context
/// only, never from the result, so a forged result can't point it at another pull request.
/// </summary>
/// <param name="context">The provider context, with its capabilities derived.</param>
/// <param name="secrets">The job's credentials; the API token posts.</param>
/// <param name="client">The provider's comment client, built on the CLI's one <see cref="HttpClient"/>.</param>
/// <param name="publisher">Finds, updates or creates Xping's own comment.</param>
/// <param name="scrubber">Scrubs XPD050's message.</param>
/// <param name="noComment"><c>check --no-comment</c>: never post.</param>
internal sealed class PrCommentReporter(
    ProviderContext context,
    ProviderSecrets secrets,
    IVcsProvider client,
    CommentPublisher publisher,
    MessageScrubber scrubber,
    bool noComment = false) : IReporter
{
    public string Name => "prComment";

    public async Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        // No capability means no call and no diagnostic here: Spec 038 turns it into its one note.
        if (noComment
            || result.Mode != CheckMode.Ci
            || !context.Capabilities.Comment.IsAvailable
            || secrets.Api is not { } credential
            || context.PullRequest is not { } pullRequest
            || VcsRepositoryRef.For(context) is not { } repository)
        {
            return [];
        }

        CommentBody body = CommentReport.Render(result, context.Provider);
        CommentWrite write = body.Kind == CommentKind.Report ? CommentWrite.CreateOrUpdate : CommentWrite.UpdateOnly;
        CommentPublishResult published = await publisher
            .PublishAsync(new CommentTarget(client, repository, pullRequest.Number, credential), body.Markdown, write, cancellationToken)
            .ConfigureAwait(false);

        return published is { Outcome: CommentPublishOutcome.Failed, Failure: { } failure }
            ? [scrubber.Scrub(DiagnosticCodes.Create(DiagnosticCodes.CommentNotPosted, Message(context.Provider, failure)))]
            : [];
    }

    /// <summary>XPD050's text: the step and status from the failure, then why (Spec 035 §9.4).</summary>
    internal static string Message(SessionCiProvider provider, VcsCallFailure failure)
    {
        string? why = failure.Kind switch
        {
            VcsFailureKind.Unauthorized or VcsFailureKind.Forbidden => Permission(provider),
            VcsFailureKind.NotFound => "pull request or comment not found",
            VcsFailureKind.RateLimited => "rate limited",
            VcsFailureKind.Transient => "the provider didn't answer",
            VcsFailureKind.InvalidBody => "the provider refused the comment",
            _ => null,
        };

        return why is null
            ? $"The PR comment was not posted: {failure.Message}."
            : $"The PR comment was not posted: {failure.Message}; {why}.";
    }

    private static string? Permission(SessionCiProvider provider) => provider switch
    {
        SessionCiProvider.GitHub => "the token needs `pull-requests: write`",
        SessionCiProvider.GitLab => "XPING_GITLAB_TOKEN needs the `api` scope and the Reporter role or higher",
        SessionCiProvider.AzureDevOps => "the build service needs \"Contribute to pull requests\" on the repository",
        _ => null,
    };
}
