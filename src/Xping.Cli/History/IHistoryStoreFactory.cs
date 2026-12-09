// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;

namespace Xping.Cli.History;

/// <summary>
/// Opens history for a command (Spec 038 §9): <see cref="HistoryStores"/> in production; a test's
/// store over a local bare repository, which no provider adapter can name (Spec 026 §3.1 builds
/// https URLs).
/// </summary>
internal interface IHistoryStoreFactory
{
    /// <summary>Opens history for reading, as <see cref="HistoryStores.OpenForRead"/>.</summary>
    /// <param name="provider">The resolved provider, with the context as completed by the lookups.</param>
    /// <param name="historyRef">The resolved <c>history.ref</c>.</param>
    /// <param name="repoRoot">The repository's folder, for the local ref.</param>
    /// <param name="local">Read the local ref even in CI.</param>
    /// <param name="cancellationToken">Cancels the local git calls.</param>
    /// <returns>The store, none with XPD042, or a refusal with XPD043.</returns>
    HistoryStoreOpening OpenForRead(
        ProviderResolution provider, string historyRef, string repoRoot, bool local, CancellationToken cancellationToken);

    /// <summary>Opens history for <c>history verify</c>, as <see cref="HistoryStores.OpenForVerify"/> (Spec 084 §5).</summary>
    /// <param name="provider">The resolved provider.</param>
    /// <param name="historyRef">The resolved <c>history.ref</c>.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="cancellationToken">Cancels the local git calls.</param>
    /// <returns>A read-only store that can fetch the whole ref, or a refusal.</returns>
    HistoryStoreOpening OpenForVerify(
        ProviderResolution provider, string historyRef, string repoRoot, CancellationToken cancellationToken);

    /// <summary>Opens history for writing, as <see cref="HistoryStores.OpenForWrite"/> (Spec 040 §4.6).</summary>
    /// <param name="provider">The resolved provider, with the context as completed by the lookups.</param>
    /// <param name="historyRef">The resolved <c>history.ref</c>.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="cancellationToken">Cancels the local git calls.</param>
    /// <returns>A writable store, or a refusal.</returns>
    HistoryStoreOpening OpenForWrite(
        ProviderResolution provider, string historyRef, string repoRoot, CancellationToken cancellationToken);
}
