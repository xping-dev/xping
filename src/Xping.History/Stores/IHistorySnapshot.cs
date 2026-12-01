// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Stores;

/// <summary>
/// A consistent read-only view of a history at one point in time (Spec 006 §11). Every read sees
/// one state; changes after it was opened aren't visible.
/// </summary>
/// <remarks>TODO(spec): Spec 006 phase 4 adds <c>IHistoryStore</c>, which opens it, and the contract suite.</remarks>
public interface IHistorySnapshot
{
    /// <summary>Opaque; a commit SHA for git.</summary>
    string Version { get; }

    /// <summary>The paths under <paramref name="prefix"/>, recursively.</summary>
    /// <param name="prefix">A folder, ending with <c>/</c>, or a file path.</param>
    /// <returns>The paths, ordinal.</returns>
    IReadOnlyList<string> List(string prefix);

    /// <summary>Reads one file.</summary>
    /// <param name="path">Its path.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Its bytes, or null when it doesn't exist.</returns>
    Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Reads many files in one batch: a store that fetches lazily fetches every missing path in one
    /// request. Returns the same bytes as <see cref="ReadAsync"/> for each path.
    /// </summary>
    /// <param name="paths">The paths.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The files by path; missing paths are left out.</returns>
    Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(
        IReadOnlyList<string> paths, CancellationToken cancellationToken);
}
