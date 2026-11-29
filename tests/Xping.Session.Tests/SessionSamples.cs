// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Testing;

namespace Xping.Session.Tests;

/// <summary>The session fixtures in <c>samples/sessions/v1</c>.</summary>
internal static class SessionSamples
{
    public static string Directory { get; } = RepositoryPaths.Combine("samples", "sessions", "v1");

    public static string Read(string file) => File.ReadAllText(Path.Combine(Directory, file));
}
