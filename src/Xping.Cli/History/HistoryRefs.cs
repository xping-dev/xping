// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Runs;
using Xping.History.Git;
using Xping.Providers;

namespace Xping.Cli.History;

/// <summary>
/// The branches a <c>history.ref</c> is checked against (Spec 026 §3.2), shared by
/// <see cref="HistoryStores"/> and <c>check</c>, which runs the check before it decides whether to
/// read at all (Spec 038 §4.5).
/// </summary>
internal static class HistoryRefs
{
    private const string OriginHead = "refs/remotes/origin/HEAD";
    private const string OriginPrefix = "refs/remotes/origin/";

    /// <summary>
    /// The ref checks: in CI the context's default branch, and its branch where it is the one being
    /// built; outside CI <c>origin/HEAD</c>'s target and the checked-out branch.
    /// </summary>
    /// <param name="git">Runs the local git calls.</param>
    /// <param name="context">The provider context; null outside CI.</param>
    /// <param name="historyRef">The resolved <c>history.ref</c>.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="cancellationToken">Cancels the git calls.</param>
    /// <returns>XPD043, or null when the ref may be used.</returns>
    public static Diagnostic? Check(
        GitRunner git, ProviderContext? context, string historyRef, string repoRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        if (context is not null)
        {
            string? current = context.Event is RunEvent.Push or RunEvent.Scheduled or RunEvent.Manual ? context.Branch : null;
            return HistoryRefGuard.Check(historyRef, context.DefaultBranch, current);
        }

        return HistoryRefGuard.Check(
            historyRef, LocalDefaultBranch(git, repoRoot, cancellationToken), LocalBranch(git, repoRoot, cancellationToken));
    }

    /// <summary>The branch <c>refs/remotes/origin/HEAD</c> points to, without <c>origin/</c>.</summary>
    /// <param name="git">Runs the git call.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="cancellationToken">Cancels the git call.</param>
    /// <returns>The branch; null when unknown.</returns>
    public static string? LocalDefaultBranch(GitRunner git, string repoRoot, CancellationToken cancellationToken)
    {
        string? target = SymbolicRef(git, repoRoot, ["symbolic-ref", "--quiet", OriginHead], cancellationToken);
        return target is not null && target.StartsWith(OriginPrefix, StringComparison.Ordinal) && target.Length > OriginPrefix.Length
            ? target[OriginPrefix.Length..]
            : null;
    }

    private static string? LocalBranch(GitRunner git, string repoRoot, CancellationToken cancellationToken) =>
        SymbolicRef(git, repoRoot, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken);

    // Unknown (no origin/HEAD, a detached HEAD, not a repo) isn't checked. A ref read never needs
    // an object, so no call here may fetch one (stats promises no network call, Spec 083 §4.2).
    private static string? SymbolicRef(GitRunner git, string repoRoot, string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            GitResult result = git.Run(repoRoot, arguments, new GitRunOptions { NoLazyFetch = true }, cancellationToken);
            return result.Succeeded && result.FirstLine.Length > 0 ? result.FirstLine : null;
        }
        catch (GitException)
        {
            return null;
        }
    }
}
