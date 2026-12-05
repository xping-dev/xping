// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.InteropServices;
using Xping.Session.Store.Internals;

namespace Xping.Session.Tests.Store;

public sealed class LocalStoreReviewFixesTests : IDisposable
{
    private readonly string _root;

    public LocalStoreReviewFixesTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "xping-review-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void ResolveFallsBackToTheProfileWhenTheRepositoryRootIsNotWritable()
    {
        // The documented fallback covers "the root is not writable", but resolution never checked,
        // so a read-only checkout silently lost every run instead of falling back.
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return; // chmod semantics differ; the behaviour is verified on Unix CI.

        // Arrange — a repository root that cannot be written to.
        string repo = Path.Combine(_root, "readonly-repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string start = Path.Combine(repo, "tests", "bin");
        Directory.CreateDirectory(start);

        File.SetUnixFileMode(
            repo,
            UnixFileMode.UserRead | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        try
        {
            // Act
            string? resolved = LocalStorePathResolver.Resolve(start);

            // Assert — not the unwritable repository root.
            Assert.NotNull(resolved);
            Assert.NotEqual(
                Path.Combine(repo, LocalStorePathResolver.StoreDirectoryName), resolved);
        }
        finally
        {
            File.SetUnixFileMode(
                repo,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void ResolveStillPrefersAWritableRepositoryRoot()
    {
        string repo = Path.Combine(_root, "writable-repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string start = Path.Combine(repo, "tests", "bin");
        Directory.CreateDirectory(start);

        Assert.Equal(
            Path.Combine(repo, LocalStorePathResolver.StoreDirectoryName),
            LocalStorePathResolver.Resolve(start));
    }
}
