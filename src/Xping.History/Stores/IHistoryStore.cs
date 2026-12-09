// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Stores;

/// <summary>
/// Where a history lives (Spec 006 §11). The store moves bytes; <c>HistoryJson</c> (de)serializes.
/// Every implementation passes the shared contract suite (<c>HistoryStoreContract</c>). No method
/// edits a run file. Errors other than the two results (network, permissions) are exceptions whose
/// message never contains a credential.
/// </summary>
public interface IHistoryStore
{
    /// <summary>Opens a consistent read-only view at one point in time.</summary>
    /// <param name="cancellationToken">Cancels the open.</param>
    /// <returns>The snapshot; null when there is no history.</returns>
    Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Adds one run or change file, atomically: a reader sees the whole file or nothing. Never
    /// overwrites, and doesn't compare content. Concurrent appends of different paths all land: the
    /// store retries internally. Creates <c>meta.json</c> when the history doesn't exist.
    /// </summary>
    /// <param name="path">
    /// A run file, flat under <c>runs/</c>, or a change file, <c>changes/&lt;xx&gt;/&lt;name&gt;</c> with
    /// <c>xx</c> two lowercase hex characters (Spec 083 §5.4).
    /// </param>
    /// <param name="content">The file's bytes.</param>
    /// <param name="cancellationToken">Cancels the append.</param>
    /// <returns><see cref="AppendResult.AlreadyExists"/> when the path exists, whatever its content.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> isn't a run or change file path.</exception>
    Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>
    /// Adds run and change files as one atomic change (one commit for git): a reader sees all of them
    /// or none. Each path behaves as in <see cref="AppendRunAsync"/>. When every path exists nothing
    /// is written. <see cref="AppendRunAsync"/> is a batch of one.
    /// </summary>
    /// <param name="files">Run and change file paths, as <see cref="AppendRunAsync"/> takes them, with their bytes.</param>
    /// <param name="cancellationToken">Cancels the append.</param>
    /// <returns>One result per file, in the order given.</returns>
    /// <exception cref="ArgumentException">
    /// A path isn't a run or change file path, a path appears twice, or the batch is over
    /// <see cref="AppendLimits.MaxFiles"/> files or <see cref="AppendLimits.MaxBytes"/> bytes.
    /// </exception>
    Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <c>stats/</c> files and deletes <c>runs/</c> and <c>changes/</c> files as one atomic
    /// change. Files appended after <paramref name="basedOn"/> are kept. Deleting a missing path is
    /// not an error.
    /// </summary>
    /// <param name="basedOn">The snapshot the compaction was planned on, opened from this store.</param>
    /// <param name="changes">
    /// The changes by path: a <c>stats/</c> file with its content, or null to delete it; a
    /// <c>runs/</c> or <c>changes/</c> file with null to delete it.
    /// </param>
    /// <param name="cancellationToken">Cancels the commit.</param>
    /// <returns>
    /// <see cref="CompactResult.Conflict"/>, changing nothing, when any <c>stats/</c> file differs from
    /// <paramref name="basedOn"/>: another compaction won.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// A change other than a <c>stats/</c> write or delete or a <c>runs/</c> or <c>changes/</c> delete, or a snapshot not
    /// opened from this store.
    /// </exception>
    Task<CompactResult> CommitCompactionAsync(
        IHistorySnapshot basedOn,
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes,
        CancellationToken cancellationToken);
}

/// <summary>What <see cref="IHistoryStore.AppendRunAsync"/> did.</summary>
public enum AppendResult
{
    /// <summary>The run file was added.</summary>
    Added,

    /// <summary>The path already existed; nothing was written.</summary>
    AlreadyExists,
}

/// <summary>What <see cref="IHistoryStore.CommitCompactionAsync"/> did.</summary>
public enum CompactResult
{
    /// <summary>Every change was applied.</summary>
    Committed,

    /// <summary>A <c>stats/</c> file changed since the snapshot; nothing was applied.</summary>
    Conflict,
}
