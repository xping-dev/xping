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
    public void ConfigEnvironmentComesAfterTheInheritedEntries()
    {
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "safe.directory",
            ["GIT_CONFIG_VALUE_0"] = "*",
        };

        GitRunner.AddConfigEnvironment(environment, [new("http.extraHeader", string.Empty), new("credential.helper", string.Empty)]);

        Assert.Equal("3", environment["GIT_CONFIG_COUNT"]);
        Assert.Equal("safe.directory", environment["GIT_CONFIG_KEY_0"]);
        Assert.Equal("http.extraHeader", environment["GIT_CONFIG_KEY_1"]);
        Assert.Equal("credential.helper", environment["GIT_CONFIG_KEY_2"]);
        Assert.Equal(string.Empty, environment["GIT_CONFIG_VALUE_2"]);
    }

    [Fact]
    public void InheritedConfigEnvironmentCanBeDropped()
    {
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_PARAMETERS"] = "'http.extraheader=X: 1'",
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "credential.helper",
            ["GIT_CONFIG_VALUE_0"] = "store",
            ["GIT_CONFIG_GLOBAL"] = "/home/me/.gitconfig",
            ["PATH"] = "/usr/bin",
        };

        GitRunner.DropConfigEnvironment(environment);

        Assert.Equal(["GIT_CONFIG_GLOBAL", "PATH"], environment.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ConfigEnvironmentReachesGitWithoutTheCommandLine()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        GitRunOptions options = new()
        {
            DropInheritedConfigEnvironment = true,
            ConfigEnvironment = [new("xping.probe", "from-environment")],
        };

        GitResult probe = Git.Run(repo.Root, ["config", "--get", "xping.probe"], options, Token);

        Assert.True(probe.Succeeded, probe.Error);
        Assert.Equal("from-environment", probe.FirstLine);
    }

    [Fact]
    public void OutputPastTheLimitStopsGit()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("one", ("a.txt", new string('a', 4096)));

        GitResult shown = Git.Run(repo.Root, ["cat-file", "-p", head + ":a.txt"], new GitRunOptions { MaxOutputBytes = 100 }, Token);
        GitResult whole = Git.Run(repo.Root, ["cat-file", "-p", head + ":a.txt"], new GitRunOptions { MaxOutputBytes = 4096 }, Token);

        Assert.True(shown.OutputLimitReached);
        Assert.Equal(100, shown.Output.Length);
        Assert.False(whole.OutputLimitReached);
        Assert.Equal(4096, whole.Output.Length);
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
