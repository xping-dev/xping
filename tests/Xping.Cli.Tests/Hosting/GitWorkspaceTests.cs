// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Core.Git;
using Xping.Testing;

namespace Xping.Cli.Tests.Hosting;

public sealed class GitWorkspaceTests
{
    [Fact]
    public void TheRepoRootIsFoundFromASubfolder()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write("src/App/a.txt", "a\n");
        string expected = Path.GetFullPath(repo.Run("rev-parse", "--show-toplevel"));

        GitWorkspace workspace = new(new GitRunner(), Path.Combine(repo.Root, "src", "App"));

        Assert.Equal(expected, workspace.FindRepoRoot());
    }

    [Fact]
    public void OutsideARepoThereIsNoRoot()
    {
        string folder = Path.Combine(Path.GetTempPath(), "xping-nogit-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        try
        {
            GitWorkspace workspace = new(new GitRunner(), folder);

            Assert.Null(workspace.FindRepoRoot());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TrackedConfigFilesAreListedAtAnyDepth()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write(".xping.yml", "version: 1\n");
        repo.Write("svc/api/.xping.yaml", "version: 1\n");
        repo.Write("svc/other.yml", "x: 1\n");
        repo.Commit("config");
        repo.Write("untracked/.xping.yml", "version: 1\n");

        GitWorkspace workspace = new(new GitRunner(), repo.Root);

        Assert.Equal([".xping.yml", "svc/api/.xping.yaml"], workspace.TrackedConfigFiles(repo.Root));
    }

    [Fact]
    public void AMissingGitIsAWorkspaceException()
    {
        GitWorkspace workspace = new(new GitRunner("xping-there-is-no-such-git"), Path.GetTempPath());

        WorkspaceException error = Assert.Throws<WorkspaceException>(workspace.FindRepoRoot);

        Assert.Contains("git could not be run", error.Message, StringComparison.Ordinal);
    }
}
