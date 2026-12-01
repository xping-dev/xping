// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;

namespace Xping.Cli.Tests.Hosting;

/// <summary>A workspace that runs no git: a fixed directory, repo root and tracked files.</summary>
internal sealed class FakeWorkspace(string currentDirectory, string? repoRoot = null, params string[] tracked) : IWorkspace
{
    public string CurrentDirectory { get; } = currentDirectory;

    public string? FindRepoRoot() => repoRoot;

    public IReadOnlyList<string> TrackedConfigFiles(string repoRoot) => tracked;
}
