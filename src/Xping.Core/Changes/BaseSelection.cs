// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Changes;

/// <summary>The pure decision of Spec 011 §4.1–§4.2: which rule gives the base. Tested without git.</summary>
public static class BaseSelection
{
    /// <summary>
    /// Picks the first §4.1 rule that applies. <see cref="ChangeRequest.FirstParent"/> always gives
    /// <see cref="BaseSource.FirstParent"/>, whatever the run; a head without parents is XPD024 in
    /// <c>Resolve</c>.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="headSha">H, the head commit.</param>
    /// <param name="headParents">H's parents, from the raw commit.</param>
    /// <returns>
    /// The rule, or null when there is no base input: <c>Resolve</c> then returns null, or throws XPD024
    /// when <see cref="ChangeRequest.DiffExpected"/> (§3).
    /// </returns>
    public static BaseSource? Choose(ChangeRequest request, string headSha, IReadOnlyList<string> headParents)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(headSha);
        ArgumentNullException.ThrowIfNull(headParents);

        if (request.FirstParent)
            return BaseSource.FirstParent;
        if (!string.IsNullOrEmpty(request.ExplicitBase))
            return BaseSource.Explicit;

        // WorkingTree mode has no provider inputs (§3): only --base or origin/HEAD.
        if (request.Mode == ChangeMode.WorkingTree)
            return BaseSource.OriginDefault;

        if (IsProviderMerge(request, headSha, headParents))
            return BaseSource.ProviderMergeCommit;
        if (!string.IsNullOrEmpty(request.DiffBaseSha))
            return BaseSource.DiffBaseSha;
        if (!string.IsNullOrEmpty(request.DiffBaseRef))
            return BaseSource.DiffBaseRef;
        return null;
    }

    // §4.2: a PR head that happens to be a merge of main into the branch is the PR head, not the
    // provider's merge, so the PR head SHA rules it out even when it equals CommitSha.
    private static bool IsProviderMerge(ChangeRequest request, string headSha, IReadOnlyList<string> headParents) =>
        request.ProviderMergeCommitPossible
        && headParents.Count == 2
        && string.Equals(request.ProviderCommitSha, headSha, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(request.PullRequestHeadSha, headSha, StringComparison.OrdinalIgnoreCase);
}
