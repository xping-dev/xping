// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using Xping.Session.Store.Internals;

namespace Xping.Evidence.Sessions;

/// <summary>Finds the local session store and tells a store from other directories (Spec 022 §6, §8).</summary>
/// <remarks>
/// Never creates a directory, never probes for write access and never reads environment variables:
/// the caller reads <c>XPING_LOCAL_STORE</c> and passes it in.
/// </remarks>
public static class SessionStores
{
    private const string StoreDirectoryName = ".xping";
    private const string SessionsDirectoryName = "sessions";

    /// <summary>
    /// Returns the sessions directory a command reads when no <c>--results</c> or config
    /// <c>results</c> is given (§6).
    /// </summary>
    /// <param name="startDirectory">The command's target directory: <c>--directory</c>, else the working directory.</param>
    /// <param name="explicitStore">The value of <c>XPING_LOCAL_STORE</c>, read by the caller.</param>
    /// <returns>
    /// The named store's sessions directory, whether it exists or not; else the repository's store or
    /// the SDK's profile fallback, whichever exists (the newer when both do); else <see langword="null"/>.
    /// </returns>
    public static string? Find(string startDirectory, string? explicitStore)
    {
        ArgumentException.ThrowIfNullOrEmpty(startDirectory);

        return LocalStorePathResolver.ResolveForRead(startDirectory, explicitStore);
    }

    /// <summary><see cref="Find(string, string?)"/> under a given profile base directory, for tests.</summary>
    internal static string? Find(string startDirectory, string? explicitStore, string? profileDirectory) =>
        LocalStorePathResolver.ResolveForRead(startDirectory, explicitStore, profileDirectory);

    /// <summary>Returns whether a <c>--results</c> directory is a store (§8).</summary>
    /// <param name="directory">The directory as given.</param>
    /// <param name="sessions">Its sessions directory, when it is a store.</param>
    /// <returns>
    /// <see langword="true"/> for a directory named <c>.xping</c> with a <c>sessions/</c>
    /// subdirectory (even an empty one), or a directory named <c>sessions</c> holding at least one
    /// session file. Any other directory, <c>.xping/capture/</c> included, is not a store.
    /// </returns>
    public static bool TryGetSessionsDirectory(string directory, [NotNullWhen(true)] out string? sessions)
    {
        sessions = null;
        if (string.IsNullOrWhiteSpace(directory))
            return false;

        try
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            string name = Path.GetFileName(full);

            if (string.Equals(name, StoreDirectoryName, StringComparison.Ordinal))
            {
                string inner = Path.Combine(full, SessionsDirectoryName);
                if (!Directory.Exists(inner))
                    return false;

                sessions = inner;
                return true;
            }

            // A sessions folder without the SDK's files may hold other results; it is expanded file
            // by file instead (Spec 023), so nothing in it is skipped by selection.
            if (string.Equals(name, SessionsDirectoryName, StringComparison.Ordinal)
                && Directory.Exists(full)
                && Directory.EnumerateFiles(full, SessionFileName.SearchPattern)
                    .Any(f => f.EndsWith(SessionFileName.Suffix, StringComparison.Ordinal)))
            {
                sessions = full;
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            // Not something that can be listed is not a store; the command reports it as a path.
        }

        return false;
    }
}
