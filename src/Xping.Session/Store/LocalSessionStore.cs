// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Session.Models;
using Xping.Session.Store.Internals;

namespace Xping.Session.Store;

/// <summary>
/// The local session store on disk: the SDK's write path (Spec 061 §7).
/// </summary>
/// <remarks>
/// <para>
/// It stores the whole <see cref="TestSession"/>: error text, stack traces and source locations, one
/// gzipped file per session, and applies retention after each write. It doesn't read sessions back;
/// the CLI reads the files (Spec 022). The file layout and the retention limits stay internal, so
/// every writer lays out and trims a store the same way.
/// </para>
/// <para>
/// Nothing here throws for a storage problem. A read-only checkout, a full disk, a locked file or a
/// path that can't be resolved gives "no local history" (<see cref="IsAvailable"/> is false, or
/// <see cref="Write"/> returns false): a test run never fails because its history could not be kept.
/// </para>
/// </remarks>
public sealed class LocalSessionStore
{
    /// <summary>
    /// The variable that names an explicit store, read by the SDK and the CLI. The store never reads
    /// it: callers pass its value as <c>storePath</c>.
    /// </summary>
    public const string StoreVariable = "XPING_LOCAL_STORE";

    private readonly JsonSessionStore _store;

    private LocalSessionStore(JsonSessionStore store) => _store = store;

    /// <summary>
    /// Opens the store for a test host. Never throws for a storage problem.
    /// </summary>
    /// <param name="logger">Receives storage problems at debug level.</param>
    /// <param name="startDirectory">
    /// Where the repository-root walk starts: the test binary's folder (Spec 061 §2), not a shadow
    /// copy. Defaults to the folder of this assembly.
    /// </param>
    /// <param name="storePath">
    /// An explicit store (<see cref="StoreVariable"/> or the SDK's own setting), absolute or relative
    /// to the repository root or project folder found from <paramref name="startDirectory"/>. Trimmed;
    /// blank is none, as the CLI reads the variable.
    /// </param>
    /// <returns>The store, which may report <see cref="IsAvailable"/> as false.</returns>
    public static LocalSessionStore Open(ILogger? logger = null, string? startDirectory = null, string? storePath = null) =>
        new(new JsonSessionStore(new LocalStoreOptions(), logger ?? NullLogger.Instance, startDirectory, storePath));

    /// <summary>
    /// Gets a value indicating whether the store resolved to a usable location.
    /// </summary>
    public bool IsAvailable => _store.IsAvailable;

    /// <summary>
    /// Gets the store root directory, or <see langword="null"/> when unavailable.
    /// </summary>
    public string? StorePath => _store.StorePath;

    /// <summary>
    /// Gets the directory holding session files, or <see langword="null"/> when unavailable.
    /// </summary>
    public string? SessionsPath => _store.SessionsPath;

    /// <summary>
    /// Writes one gzipped session file and applies retention. Safe from several test host processes
    /// at once: each writes its own file, through a temporary file moved into place.
    /// </summary>
    /// <param name="session">The session to write.</param>
    /// <returns><see langword="true"/> when the session was written; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public bool Write(TestSession session) => _store.Write(session);
}
