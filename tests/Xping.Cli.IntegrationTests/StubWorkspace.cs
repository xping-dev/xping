// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;

namespace Xping.Cli.IntegrationTests;

/// <summary>A workspace that runs no git: a fixed repo root, no tracked config files, and an optional failure.</summary>
/// <param name="repoRoot">The repo root, also the current directory.</param>
internal sealed class StubWorkspace(string repoRoot) : IWorkspace
{
    public string CurrentDirectory => repoRoot;

    /// <summary>Gets an exception listing the tracked config files throws: the seam for an internal error.</summary>
    public Exception? Failure { get; init; }

    public string? FindRepoRoot() => repoRoot;

    public IReadOnlyList<string> TrackedConfigFiles(string repoRoot) => Failure is null ? [] : throw Failure;
}
