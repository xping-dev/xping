// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Core/Xping.Application/Core/Services/VcsIntegration/IVcsProvider.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using Xping.Session.Models.Runs;

namespace Xping.Providers.Comments;

/// <summary>
/// One provider's comment API (Spec 035 §10). Every call goes to <see cref="VcsRepositoryRef.ApiUrl"/>
/// and returns a <see cref="VcsCallResult"/>; none throws for an HTTP failure. Cancellation propagates.
/// </summary>
public interface IVcsProvider
{
    /// <summary>The provider this client talks to.</summary>
    CiProvider Provider { get; }

    /// <summary>
    /// Fills <see cref="VcsRepositoryRef.ExternalRepositoryId"/> for providers that address
    /// repositories by id (the GitLab project id, the Azure DevOps repository GUID). GitHub returns the input.
    /// </summary>
    /// <param name="repo">The repository.</param>
    /// <param name="credential">The provider API token.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The repository, resolved.</returns>
    Task<VcsCallResult<VcsRepositoryRef>> ResolveRepositoryAsync(VcsRepositoryRef repo, VcsCredential credential, CancellationToken ct);

    /// <summary>Posts a new comment on the pull request.</summary>
    /// <param name="repo">The repository, resolved.</param>
    /// <param name="pullRequestNumber">The GitHub PR number, GitLab MR iid or Azure DevOps PR id.</param>
    /// <param name="body">The Markdown body.</param>
    /// <param name="credential">The provider API token.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The new comment's reference.</returns>
    Task<VcsCallResult<VcsCommentRef>> CreateCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, string body, VcsCredential credential, CancellationToken ct);

    /// <summary>Replaces the body of a comment <see cref="FindOwnCommentAsync"/> or <see cref="CreateCommentAsync"/> returned.</summary>
    /// <param name="repo">The repository, resolved.</param>
    /// <param name="pullRequestNumber">The pull request.</param>
    /// <param name="comment">The comment.</param>
    /// <param name="body">The new Markdown body.</param>
    /// <param name="credential">The provider API token.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>Success, or how it failed.</returns>
    Task<VcsCallResult> UpdateCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, VcsCommentRef comment, string body, VcsCredential credential, CancellationToken ct);

    /// <summary>
    /// The newest comment on the pull request whose body starts with <paramref name="marker"/> and
    /// that the token's own identity wrote (Spec 035 §9.2); a <see langword="null"/> value when none.
    /// </summary>
    /// <param name="repo">The repository, resolved.</param>
    /// <param name="pullRequestNumber">The pull request.</param>
    /// <param name="marker">The text the body must start with.</param>
    /// <param name="credential">The provider API token.</param>
    /// <param name="ct">Cancels the calls.</param>
    /// <returns>The comment's reference and body.</returns>
    Task<VcsCallResult<VcsComment?>> FindOwnCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, string marker, VcsCredential credential, CancellationToken ct);
}

/// <summary>A comment Xping found: its reference, and its body so an unchanged one isn't written again.</summary>
/// <param name="Ref">The reference.</param>
/// <param name="Body">The body as the provider returned it.</param>
public sealed record VcsComment(VcsCommentRef Ref, string Body);
