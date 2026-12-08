// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;

namespace Xping.Session.Store;

/// <summary>
/// Persists complete test sessions on the developer's machine: the SDK's write path.
/// </summary>
/// <remarks>
/// <para>
/// It stores the whole <see cref="TestSession"/>: error text, stack traces, source locations,
/// orchestration and network data, and applies the retention policy after each write. Readers go
/// to the files directly (<see cref="SessionsPath"/>); this interface does not read them back.
/// </para>
/// <para>
/// Implementations must never throw as a result of storage problems. A read-only checkout, a full
/// disk or a locked file has to degrade to "no local history" — failing a developer's test run
/// because an observability side-channel could not write is never an acceptable trade.
/// </para>
/// </remarks>
internal interface ILocalSessionStore
{
    /// <summary>
    /// Gets a value indicating whether the store resolved to a usable location.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Gets the store root directory, or <see langword="null"/> when unavailable.
    /// </summary>
    string? StorePath { get; }

    /// <summary>
    /// Gets the directory holding session files, or <see langword="null"/> when unavailable.
    /// </summary>
    string? SessionsPath { get; }

    /// <summary>
    /// Writes a session and applies the retention policy.
    /// </summary>
    /// <param name="session">The session to persist.</param>
    /// <returns>
    /// <see langword="true"/> when the session was written; otherwise <see langword="false"/>.
    /// </returns>
    bool Write(TestSession session);
}
