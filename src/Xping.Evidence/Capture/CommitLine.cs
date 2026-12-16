// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Git;

namespace Xping.Evidence.Capture;

/// <summary>
/// Whether commits are on HEAD's line of history: HEAD or an ancestor of it (Spec 080 §6.2). Git is
/// asked only when a group needs it.
/// </summary>
internal sealed class CommitLine(GitRunner git, string directory, CancellationToken cancellationToken)
{
    private readonly Dictionary<string, bool> _known = new(StringComparer.OrdinalIgnoreCase);
    private bool _asked;
    private bool _failed;
    private string? _head;

    /// <summary>Whether a group captured at this commit is current.</summary>
    /// <param name="commit">The commit; null when the group recorded none.</param>
    /// <returns>
    /// Without a HEAD (no repository, an unborn branch), only a group without a commit; else one on
    /// HEAD's line. Never when git can't say.
    /// </returns>
    public bool Holds(string? commit)
    {
        if (!_asked)
        {
            _asked = true;
            GitResult? result = Run("rev-parse", "--verify", "--quiet", "HEAD^{commit}");
            _failed = result is null;
            _head = result is { Succeeded: true } ? result.FirstLine : null;
        }

        if (_failed)
            return false;
        if (commit is null || _head is null)
            return commit is null && _head is null;

        if (!_known.TryGetValue(commit, out bool holds))
        {
            holds = string.Equals(commit, _head, StringComparison.OrdinalIgnoreCase)
                || Run("merge-base", "--is-ancestor", commit, _head) is { Succeeded: true };
            _known[commit] = holds;
        }

        return holds;
    }

    private GitResult? Run(params string[] arguments)
    {
        try
        {
            // A partial clone must not fetch: check --local makes no network call (Spec 039 §5).
            return git.Run(directory, arguments, new GitRunOptions { NoLazyFetch = true }, cancellationToken);
        }
        catch (GitException)
        {
            return null;
        }
    }
}
