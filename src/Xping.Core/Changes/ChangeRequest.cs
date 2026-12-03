// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Changes;

/// <summary>What the head side of a change is (Spec 011 §3).</summary>
public enum ChangeMode
{
    /// <summary>A commit: <c>HEAD</c> in CI, the given head in batch mode.</summary>
    Commits,

    /// <summary>The working tree on top of <c>HEAD</c>, plus untracked test files (<c>check --local</c>).</summary>
    WorkingTree,
}

/// <summary>What a caller asks the change set for (Spec 011 §10).</summary>
/// <param name="RepoRoot">The repository's root folder.</param>
/// <param name="Mode">Commits or the working tree.</param>
/// <param name="ExplicitBase"><c>--base</c>, or batch mode's base.</param>
/// <param name="DiffBaseSha">Spec 008 <c>DiffBase.Sha</c>.</param>
/// <param name="DiffBaseRef">Spec 008 <c>DiffBase.Ref</c>, a branch name.</param>
/// <param name="Head">Batch mode's head; null: <c>HEAD</c>.</param>
/// <param name="ProviderCommitSha">Spec 008 <c>CommitSha</c> (§4.2, §4.4).</param>
/// <param name="PullRequestHeadSha">Spec 008 <c>PullRequest.HeadSha</c> (§4.2).</param>
/// <param name="DiffExpected">A PR or merge-queue run: no base is XPD024, not a null range (§3).</param>
/// <param name="ProviderMergeCommitPossible">
/// The run is a PR or a merge train with one PR (§4.2); the CLI sets it from the run event.
/// </param>
/// <param name="AllowFetch">Whether git may fetch from <c>origin</c>; CI only.</param>
/// <param name="FirstParent">§4.1 rule 0: the base is the head's first parent (Spec 083).</param>
public sealed record ChangeRequest(
    string RepoRoot,
    ChangeMode Mode,
    string? ExplicitBase,
    string? DiffBaseSha,
    string? DiffBaseRef,
    string? Head,
    string? ProviderCommitSha,
    string? PullRequestHeadSha,
    bool DiffExpected,
    bool ProviderMergeCommitPossible,
    bool AllowFetch,
    bool FirstParent = false);
