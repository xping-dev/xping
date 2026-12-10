// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using System.Text;
using Xping.Session.Models;
using Xping.Session.Serialization;
using Xping.Session.Store;
using Xping.Session.Store.Internals;

namespace Xping.Session.Tests.Store;

/// <summary>
/// Reads back what a store holds, so write and retention tests can observe it. The store itself
/// only writes.
/// </summary>
internal static class StoredSessions
{
    /// <summary>
    /// Reads every session file in the store, newest name first.
    /// </summary>
    /// <param name="store">The store to read.</param>
    /// <param name="assembly">When given, only the files whose sessions cover this assembly.</param>
    /// <returns>The sessions, whole.</returns>
    public static IReadOnlyList<TestSession> Read(LocalSessionStore store, string? assembly = null) =>
        Read(store.SessionsPath, assembly);

    /// <inheritdoc cref="Read(LocalSessionStore, string?)"/>
    public static IReadOnlyList<TestSession> Read(JsonSessionStore store, string? assembly = null) =>
        Read(store.SessionsPath, assembly);

    private static IReadOnlyList<TestSession> Read(string? sessionsPath, string? assembly)
    {
        string directory = sessionsPath ?? throw new InvalidOperationException("The store is unavailable.");
        if (!Directory.Exists(directory))
            return [];

        var sessions = new List<TestSession>();

        foreach (string path in Directory
            .GetFiles(directory, SessionFileName.SearchPattern)
            .OrderByDescending(p => p, StringComparer.Ordinal))
        {
            TestSession session = ReadFile(path);

            if (assembly == null || SessionAssemblies.Of(session).Contains(assembly, StringComparer.Ordinal))
                sessions.Add(session);
        }

        return sessions;
    }

    private static TestSession ReadFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);

        return SessionDocument.Read(reader.ReadToEnd()).Session;
    }
}
