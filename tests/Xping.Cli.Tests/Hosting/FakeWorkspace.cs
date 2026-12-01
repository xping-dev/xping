// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;

namespace Xping.Cli.Tests.Hosting;

/// <summary>A workspace that runs no git: a fixed directory, repo root and tracked files.</summary>
internal sealed class FakeWorkspace(string currentDirectory, string? repoRoot = null, params string[] tracked) : IWorkspace
{
    public string CurrentDirectory { get; } = currentDirectory;

    /// <summary>Gets or sets a git failure every git call throws, as <see cref="GitWorkspace"/> does.</summary>
    public string? GitFailure { get; init; }

    public string? FindRepoRoot() => GitFailure is null ? repoRoot : throw new WorkspaceException(GitFailure);

    public IReadOnlyList<string> TrackedConfigFiles(string repoRoot) =>
        GitFailure is null ? tracked : throw new WorkspaceException(GitFailure);
}
