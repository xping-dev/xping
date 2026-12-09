// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests;

/// <summary>How the commands find, load and check <c>.xping.yml</c> (Spec 005 §3, §9), against a temp git repo.</summary>
public sealed class ConfigWiringTests : IDisposable
{
    private const string IgnoredMessage = "ignored: Xping reads only the root `.xping.yml`; move per-folder policy into `overrides`";

    private static readonly string InvalidConfig =
        File.ReadAllText(RepositoryPaths.Combine("samples", "config", "invalid", "unknown-key.xping.yml"));

    private static readonly string ValidConfig =
        File.ReadAllText(RepositoryPaths.Combine("samples", "config", "valid", "minimal.xping.yml"));

    private readonly TempDirectory _repo = new();

    public void Dispose() => _repo.Dispose();

    private async Task InitRepoAsync()
    {
        await XpingProcess.GitAsync(_repo.Path, "init", "-q");
        await XpingProcess.GitAsync(_repo.Path, "add", "-A");
    }

    // check reads config from commits, never the working tree (Spec 038 §4.3).
    private async Task InitAndCommitAsync()
    {
        await InitRepoAsync();
        await XpingProcess.GitAsync(
            _repo.Path, "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "--no-verify", "-m", "init");
    }

    [Fact]
    public async Task CheckReadsTheHeadCommitsConfig()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        await InitAndCommitAsync();

        var (exitCode, _, error) = await XpingProcess.RunAsync(_repo.Path, "check", "--base", "HEAD");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(".xping.yml:3:1: unknown key 'polcy' at the root; did you mean 'policy'?", error, StringComparison.Ordinal);
    }

    // record and compact refuse outside CI before they read config (Spec 040 §4.2, Spec 041 §4.2).
    [Theory]
    [InlineData("backfill")]
    public async Task AnInvalidConfigExitsWithInputError(string command)
    {
        _repo.Write(".xping.yml", InvalidConfig);
        await InitRepoAsync();

        var (exitCode, _, error) = await XpingProcess.RunAsync(_repo.Path, command);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(".xping.yml:3:1: unknown key 'polcy' at the root; did you mean 'policy'?", error, StringComparison.Ordinal);
        Assert.DoesNotContain("not implemented", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("history.ref 'HEAD'", "compact", "--history-ref", "HEAD")]
    [InlineData("history.retainDays is 0", "compact", "--retain-days", "0")]
    [InlineData("history.retainDays is 3651", "compact", "--retain-days", "3651")]
    [InlineData("history.ref 'a..b'", "record", "--history-ref", "a..b")]
    [InlineData("history.ref 'refs/x'", "backfill", "--history-ref", "refs/x")]
    public async Task ABadHistoryRefOrRetainDaysIsAUsageError(string message, params string[] args)
    {
        await InitRepoAsync();

        var (exitCode, _, error) = await XpingProcess.RunAsync(_repo.Path, args);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains(message, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGoodHistoryRefAndRetainDaysAreAccepted()
    {
        await InitRepoAsync();

        var (exitCode, _, error) = await XpingProcess.RunAsync(
            _repo.Path, "compact", "--history-ref", "team/xping-history", "--retain-days", "30", "--provider", "none");

        // Parsed, then refused outside CI (Spec 041 §11.2).
        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("compact runs only in CI: --provider none turns CI off.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRootConfigIsReadFromASubdirectory()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        _repo.Write("src/App/Program.cs", "// app");
        await InitAndCommitAsync();

        var (exitCode, _, error) = await XpingProcess.RunAsync(Path.Combine(_repo.Path, "src", "App"), "check", "--base", "HEAD");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.StartsWith(".xping.yml:3:1: unknown key 'polcy'", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OutsideARepoTheCurrentDirectoryIsUsed()
    {
        _repo.Write(".xping.yml", InvalidConfig);

        var (exitCode, _, error) = await XpingProcess.RunAsync(_repo.Path, "backfill");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(".xping.yml:3:1: unknown key 'polcy'", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFileGivesTheDefaults()
    {
        _repo.Write("README.md", "# repo");
        await InitAndCommitAsync();

        var (exitCode, _, error) = await XpingProcess.RunAsync(_repo.Path, "check", "--base", "HEAD");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.DoesNotContain(".xping", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("record")]
    [InlineData("compact")]
    [InlineData("backfill")]
    public async Task ThereIsNoConfigOption(string command)
    {
        var (exitCode, _, error) = await XpingProcess.RunAsync(_repo.Path, command, "--config", "weak.yml");

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--config", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckHasNoHistoryRefOption()
    {
        var (exitCode, _, _) = await XpingProcess.RunAsync(_repo.Path, "check", "--history-ref", "xping-history");

        Assert.Equal(ExitCodes.UsageError, exitCode);
    }

    [Fact]
    public async Task ANestedConfigIsReportedAndIgnored()
    {
        _repo.Write(".xping.yml", ValidConfig);
        _repo.Write(".xping.yaml", InvalidConfig);
        _repo.Write("legacy/.xping.yml", InvalidConfig);
        await InitAndCommitAsync();

        // Not in the head commit: check lists the commit's paths, not the working tree's (Spec 038 §4.3).
        _repo.Write("untracked/.xping.yml", InvalidConfig);

        var (exitCode, _, error) = await XpingProcess.RunAsync(_repo.Path, "check", "--base", "HEAD");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains($".xping.yaml: {IgnoredMessage}", error, StringComparison.Ordinal);
        Assert.Contains($"legacy/.xping.yml: {IgnoredMessage}", error, StringComparison.Ordinal);
        Assert.DoesNotContain("untracked/", error, StringComparison.Ordinal);

        // Never parsed: the nested files' errors don't appear.
        Assert.DoesNotContain("polcy", error, StringComparison.Ordinal);
    }
}
