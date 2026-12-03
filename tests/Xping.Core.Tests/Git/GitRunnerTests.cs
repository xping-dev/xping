// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Git;
using Xping.Testing;

namespace Xping.Core.Tests.Git;

public sealed class GitRunnerTests
{
    private static readonly GitRunner Git = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void GitDirInTheEnvironmentIsIgnored()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        using TempGitRepo other = TempGitRepo.Init();
        string head = repo.Commit("in repo");
        other.Commit("in other");

        // What a git hook that runs dotnet test exports.
        GitRunOptions options = new()
        {
            Environment = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_DIR"] = Path.Combine(other.Root, ".git"),
                ["GIT_WORK_TREE"] = other.Root,
                ["GIT_INDEX_FILE"] = Path.Combine(other.Root, ".git", "index"),
            },
        };

        GitResult result = Git.Run(repo.Root, ["rev-parse", "HEAD"], options, Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(head, result.FirstLine);
    }

    [Fact]
    public void EnvironmentConfigIsKept()
    {
        using TempGitRepo repo = TempGitRepo.Init();

        // Container jobs pass safe.directory this way.
        GitRunOptions options = new()
        {
            Environment = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_CONFIG_COUNT"] = "2",
                ["GIT_CONFIG_KEY_0"] = "safe.directory",
                ["GIT_CONFIG_VALUE_0"] = "*",
                ["GIT_CONFIG_KEY_1"] = "color.ui",
                ["GIT_CONFIG_VALUE_1"] = "always",
            },
        };

        GitResult safe = Git.Run(repo.Root, ["config", "--get", "safe.directory"], options, Token);
        GitResult color = Git.Run(repo.Root, ["config", "--get", "color.ui"], options, Token);

        Assert.Equal("*", safe.FirstLine);
        Assert.Equal("false", color.FirstLine);
    }

    [Fact]
    public void TheEnvironmentIsFixedForEveryCall()
    {
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["GIT_DIR"] = "/elsewhere/.git",
            ["GIT_OBJECT_DIRECTORY"] = "/elsewhere/objects",
            ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = "/elsewhere/alt",
            ["GIT_NAMESPACE"] = "ns",
            ["GIT_CONFIG_COUNT"] = "1",
            ["LC_ALL"] = "de_DE.UTF-8",
            ["PATH"] = "/usr/bin",
        };

        GitRunner.PrepareEnvironment(environment, noLazyFetch: true);

        Assert.DoesNotContain("GIT_DIR", environment.Keys);
        Assert.DoesNotContain("GIT_OBJECT_DIRECTORY", environment.Keys);
        Assert.DoesNotContain("GIT_ALTERNATE_OBJECT_DIRECTORIES", environment.Keys);
        Assert.DoesNotContain("GIT_NAMESPACE", environment.Keys);
        Assert.Equal("1", environment["GIT_CONFIG_COUNT"]);
        Assert.Equal("/usr/bin", environment["PATH"]);
        Assert.Equal("C", environment["LC_ALL"]);
        Assert.Equal("C", environment["LANGUAGE"]);
        Assert.Equal("0", environment["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("0", environment["GIT_OPTIONAL_LOCKS"]);
        Assert.Equal("1", environment["GIT_NO_LAZY_FETCH"]);
    }

    [Fact]
    public void LazyFetchIsLeftAloneInCi()
    {
        Dictionary<string, string?> environment = new(StringComparer.Ordinal);

        GitRunner.PrepareEnvironment(environment, noLazyFetch: false);

        Assert.DoesNotContain("GIT_NO_LAZY_FETCH", environment.Keys);
    }

    [Fact]
    public void StandardInputReachesGitAndOutputComesBackAsBytes()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        byte[] content = [0x61, 0x00, 0xFF, 0x0A];

        GitResult hashed = Git.Run(repo.Root, ["hash-object", "--stdin"], new GitRunOptions { Input = content }, Token);

        Assert.True(hashed.Succeeded, hashed.Error);
        Assert.Equal(40, hashed.FirstLine.Length);
    }

    [Fact]
    public void AMissingGitIsAGitException()
    {
        GitRunner missing = new("xping-there-is-no-such-git");

        Assert.Throws<GitException>(() => missing.Run(Path.GetTempPath(), ["--version"], Token));
    }

    [Fact]
    public void CancellationPropagates()
    {
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Git.Run(Path.GetTempPath(), ["--version"], cancelled.Token));
    }
}
