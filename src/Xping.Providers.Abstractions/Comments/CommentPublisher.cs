// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Comments;

/// <summary>
/// Writes Xping's one comment on a pull request (Spec 035 §9.1): finds its own comment, updates it
/// or creates one, and never touches a comment someone else wrote.
/// </summary>
/// <param name="time">The retry wait goes through it, so tests never sleep.</param>
public sealed class CommentPublisher(TimeProvider time)
{
    /// <summary>
    /// The first line of Xping's comment, as <c>CommentReport.Marker</c> writes it. A test keeps the
    /// two equal: this project can't reference the reporters.
    /// </summary>
    public const string Marker = "<!-- xping:check -->";

    /// <summary>A <c>RetryAfter</c> over this is not waited: a request sent before then is refused again.</summary>
    public static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(10);

    /// <summary>The wait before the retry when the provider names none.</summary>
    public static readonly TimeSpan DefaultRetryWait = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>Publishes <paramref name="body"/> as Xping's comment.</summary>
    /// <param name="target">Where: the client, repository, pull request and token. Never read from a result.</param>
    /// <param name="body">The body; starts with <see cref="Marker"/>.</param>
    /// <param name="write">Whether a missing comment is created.</param>
    /// <param name="ct">Cancels the calls and the retry wait.</param>
    /// <returns>What happened; the failure when <see cref="CommentPublishOutcome.Failed"/>.</returns>
    public async Task<CommentPublishResult> PublishAsync(
        CommentTarget target, string body, CommentWrite write, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(body);
        IVcsProvider client = target.Client;

        VcsCallResult<VcsRepositoryRef> resolved = await CallAsync(
                () => client.ResolveRepositoryAsync(target.Repository, target.Credential, ct), r => r.Failure, retryTransient: true, ct)
            .ConfigureAwait(false);
        if (resolved.Failure is { } resolveFailure)
            return Failed(resolveFailure);
        VcsRepositoryRef repo = resolved.Value!;

        VcsCallResult<VcsComment?> found = await CallAsync(
                () => client.FindOwnCommentAsync(repo, target.PullRequestNumber, Marker, target.Credential, ct), r => r.Failure, retryTransient: true, ct)
            .ConfigureAwait(false);
        if (found.Failure is { } findFailure)
            return Failed(findFailure);

        if (found.Value is { } existing)
        {
            // GitLab stores a note without its trailing newlines (Spec 049 §16, check 3), so an exact
            // match would update on every re-run. Trailing newlines never change how the body renders.
            if (string.Equals(existing.Body.TrimEnd('\n'), body.TrimEnd('\n'), StringComparison.Ordinal))
                return new CommentPublishResult(CommentPublishOutcome.Unchanged, null);

            // An update is idempotent: a retry after a timeout writes the same body again.
            VcsCallResult updated = await CallAsync(
                    () => client.UpdateCommentAsync(repo, target.PullRequestNumber, existing.Ref, body, target.Credential, ct), r => r.Failure, retryTransient: true, ct)
                .ConfigureAwait(false);
            return updated.Failure is { } updateFailure
                ? Failed(updateFailure)
                : new CommentPublishResult(CommentPublishOutcome.Updated, null);
        }

        if (write == CommentWrite.UpdateOnly)
            return new CommentPublishResult(CommentPublishOutcome.NotNeeded, null);

        // Never retried on Transient: a timed-out create may have been stored, and a retry would post
        // a second comment. A rate-limited create was refused, so it is retried.
        VcsCallResult<VcsCommentRef> created = await CallAsync(
                () => client.CreateCommentAsync(repo, target.PullRequestNumber, body, target.Credential, ct), r => r.Failure, retryTransient: false, ct)
            .ConfigureAwait(false);
        return created.Failure is { } createFailure
            ? Failed(createFailure)
            : new CommentPublishResult(CommentPublishOutcome.Created, null);
    }

    private static CommentPublishResult Failed(VcsCallFailure failure) => new(CommentPublishOutcome.Failed, failure);

    // One retry on RateLimited, and on Transient when allowed: after RetryAfter, or 1 s without one.
    // A RetryAfter over 10 s is not waited and not retried.
    private async Task<T> CallAsync<T>(Func<Task<T>> call, Func<T, VcsCallFailure?> failureOf, bool retryTransient, CancellationToken ct)
    {
        T result = await call().ConfigureAwait(false);
        if (failureOf(result) is not { } failure)
            return result;

        bool retry = failure.Kind == VcsFailureKind.RateLimited || (retryTransient && failure.Kind == VcsFailureKind.Transient);
        TimeSpan wait = failure.RetryAfter ?? DefaultRetryWait;
        if (!retry || wait > MaxRetryWait)
            return result;

        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, _time, ct).ConfigureAwait(false);
        return await call().ConfigureAwait(false);
    }
}

/// <summary>Where a comment goes. Built from the provider context, never from a result (Spec 035 §9.1).</summary>
/// <param name="Client">The provider's comment client.</param>
/// <param name="Repository">The repository.</param>
/// <param name="PullRequestNumber">The GitHub PR number, GitLab MR iid or Azure DevOps PR id.</param>
/// <param name="Credential">The provider API token.</param>
public sealed record CommentTarget(IVcsProvider Client, VcsRepositoryRef Repository, int PullRequestNumber, VcsCredential Credential);

/// <summary>Whether a missing comment is created (Spec 035 §3).</summary>
public enum CommentWrite
{
    /// <summary>A report: create the comment, or update Xping's own.</summary>
    CreateOrUpdate,

    /// <summary>A clean or error body: update Xping's own comment only.</summary>
    UpdateOnly,
}

/// <summary>What publishing did.</summary>
public enum CommentPublishOutcome
{
    /// <summary>A new comment was posted.</summary>
    Created,

    /// <summary>Xping's comment was updated.</summary>
    Updated,

    /// <summary>Xping's comment already had this body: no call was made.</summary>
    Unchanged,

    /// <summary>No comment, and this body doesn't create one.</summary>
    NotNeeded,

    /// <summary>A call failed.</summary>
    Failed,
}

/// <summary>What publishing did, and how it failed.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Failure">The failed call; set only for <see cref="CommentPublishOutcome.Failed"/>.</param>
public sealed record CommentPublishResult(CommentPublishOutcome Outcome, VcsCallFailure? Failure);
