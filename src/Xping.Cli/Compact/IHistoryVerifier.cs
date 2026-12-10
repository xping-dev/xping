// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Git;
using Xping.History.Git;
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
    /// <exception cref="HistoryStoreException">The full fetch, or a read of the clone, failed.</exception>
    Task<HistoryVerification?> VerifyAsync(IHistoryStore store, IHistorySnapshot upTo, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// Spec 084's verifier over a full fetch (Spec 041 §4.5): every commit of the ref into a fresh bare
/// repo, then <see cref="HistoryVerifier"/> up to the snapshot's commit, not the clone's tip.
/// </summary>
/// <param name="git">Runs the clone's reads.</param>
internal sealed class FullFetchHistoryVerifier(GitRunner git) : IHistoryVerifier
{
    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException"><paramref name="store"/> isn't a git store: only it fetches the whole ref.</exception>
    public async Task<HistoryVerification?> VerifyAsync(
        IHistoryStore store, IHistorySnapshot upTo, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upTo);
        if (store is not GitHistoryStore gitStore)
            throw new InvalidOperationException("compact needs a git history store: only it fetches the whole ref.");

        // The clone belongs to the store, which deletes it when compact disposes the store.
        if (await gitStore.FetchFullAsync(cancellationToken).ConfigureAwait(false) is not { } clone)
            return null;

        GitHistoryLog log = new(git, clone);
        return await HistoryVerifier.VerifyAsync(log, clone.Tip, upTo.Version, now, cancellationToken).ConfigureAwait(false);
    }
}
