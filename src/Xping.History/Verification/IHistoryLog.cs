// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Verification;

/// <summary>
/// A read-only view of a history ref's commits (Spec 084 §11). The git one reads Spec 026's full
/// clone; tests use <see cref="InMemoryHistoryLog"/>.
/// </summary>
public interface IHistoryLog
{
    /// <summary>The repository's object format: <c>sha1</c> or <c>sha256</c> (<see cref="HistoryBlobId"/>).</summary>
    string ObjectFormat { get; }

    /// <summary>The first-parent chain ending at a commit, oldest first.</summary>
    /// <param name="upTo">The last commit of the chain.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The commits, from the root to <paramref name="upTo"/>.</returns>
    Task<IReadOnlyList<HistoryCommit>> ChainAsync(string upTo, CancellationToken cancellationToken);

    /// <summary>The history paths of a commit (<see cref="HistoryPaths.IsHistoryPath"/>) with their blob IDs.</summary>
    /// <param name="commit">The commit.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Blob IDs by path.</returns>
    Task<IReadOnlyDictionary<string, string>> TreeAsync(string commit, CancellationToken cancellationToken);

    /// <summary>Reads blobs in one batch.</summary>
    /// <param name="blobIds">The blob IDs.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bytes by blob ID.</returns>
    Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadBlobsAsync(
        IReadOnlyList<string> blobIds, CancellationToken cancellationToken);
}

/// <summary>A commit of a history ref.</summary>
/// <param name="Sha">Its ID.</param>
/// <param name="ParentCount">How many parents it has: 0 for the root, 1 for every commit the store writes.</param>
public sealed record HistoryCommit(string Sha, int ParentCount);
