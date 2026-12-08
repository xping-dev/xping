// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Git;
using Xping.History.Model;

namespace Xping.History.Git;

/// <summary>How a remote <see cref="GitHistoryStore"/> reaches its history (Spec 026 §8).</summary>
/// <param name="Remote">The history repository and its credentials.</param>
/// <param name="HistoryRef">The branch name, without <c>refs/heads/</c>.</param>
/// <param name="Writable">
/// Whether writes are allowed. With <see langword="true"/> every call, reads included, uses
/// <see cref="GitHistoryRemote.Write"/>; otherwise <see cref="GitHistoryRemote.Read"/> and writes
/// throw <see cref="InvalidOperationException"/>.
/// </param>
/// <param name="Producer">The Xping CLI written into <c>meta.json</c> by the first append.</param>
/// <param name="Time">The clock for <c>meta.json</c> and commit dates.</param>
/// <param name="Delay">Waits between tries; tests pass one that returns at once.</param>
/// <param name="Jitter">A factor in [0.5, 1] applied to each back-off.</param>
public sealed record GitHistoryStoreOptions(
    GitHistoryRemote Remote,
    string HistoryRef,
    bool Writable,
    HistoryProducer Producer,
    TimeProvider Time,
    Func<TimeSpan, CancellationToken, Task> Delay,
    Func<double> Jitter);

/// <summary>A full, unshallow clone of the history ref (Spec 026 §5.6), for Spec 084's replay.</summary>
/// <param name="Path">The bare repository's folder; deleted with the store.</param>
/// <param name="Tip">The fetched tip's commit SHA.</param>
public sealed record GitHistoryClone(string Path, string Tip);
