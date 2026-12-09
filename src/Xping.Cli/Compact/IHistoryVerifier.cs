// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Stores;
using Xping.History.Verification;

namespace Xping.Cli.Compact;

/// <summary>
/// The seam to Spec 084 (Spec 041 §8), so tests can fail a verification without building a tampered
/// history.
/// </summary>
internal interface IHistoryVerifier
{
    /// <summary>
    /// Fetches the whole ref through <paramref name="store"/>, then verifies it up to
    /// <paramref name="upTo"/>'s commit (Spec 041 §4.5). Test fakes skip the fetch, so tests can wrap
    /// the store.
    /// </summary>
    /// <param name="store">The store <c>compact</c> opened for writing.</param>
    /// <param name="upTo">The snapshot the compaction is planned on.</param>
    /// <param name="now">The pipeline's clock, so a fixed test clock reaches Spec 084 §4.3 step 2.</param>
    /// <param name="cancellationToken">Cancels the fetch and the walk.</param>
    /// <returns>The report; null when the ref is gone.</returns>
    /// <exception cref="Xping.History.Git.HistoryStoreException">The full fetch failed.</exception>
    Task<HistoryVerification?> VerifyAsync(IHistoryStore store, IHistorySnapshot upTo, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// Phase 1's stand-in: passes every history without fetching it. The feature branch merges into
/// <c>main</c> only with the real one (Spec 041 §15).
/// </summary>
// TODO(spec 041): phase 2 replaces this with Spec 084's HistoryVerifier over FetchFullAsync (§4.5, §8).
internal sealed class UnverifiedHistoryVerifier : IHistoryVerifier
{
    /// <summary>The one instance.</summary>
    public static UnverifiedHistoryVerifier Instance { get; } = new();

    /// <inheritdoc/>
    public Task<HistoryVerification?> VerifyAsync(
        IHistoryStore store, IHistorySnapshot upTo, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upTo);
        return Task.FromResult<HistoryVerification?>(Passed(upTo.Version));
    }

    /// <summary>A passing report for <paramref name="commit"/>.</summary>
    /// <param name="commit">The verified commit.</param>
    /// <returns>The report.</returns>
    public static HistoryVerification Passed(string commit) =>
        new(Passed: true, NewerMajor: false, commit, LastGood: null, Commits: 0, Compactions: 0, Rebuilt: 0, Files: 0, [], [], []);
}
