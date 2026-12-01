// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;

namespace Xping.Cli.IntegrationTests;

/// <summary>Runs the built <c>xping</c> executable as a separate process.</summary>
public sealed class CliProcessTests
{
    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        // Outside any repo, so the result doesn't depend on a config file where the tests run.
        using var directory = new TempDirectory();
        return await XpingProcess.RunAsync(directory.Path, args);
    }

    [Fact]
    public async Task VersionExitsZero()
    {
        var (exitCode, output, _) = await RunAsync("--version");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.StartsWith("2.0.0", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HelpNamesTheExecutableXping()
    {
        var (exitCode, output, _) = await RunAsync("--help");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("xping [command] [options]", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStubCommandExitsWithTheNotImplementedCode()
    {
        var (exitCode, _, error) = await RunAsync("check", "--local");

        Assert.Equal(ExitCodes.NotImplemented, exitCode);
        Assert.Contains("not implemented", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AParseErrorExitsWithTheUsageCode()
    {
        var (exitCode, _, _) = await RunAsync("check", "--no-such-option");

        Assert.Equal(ExitCodes.UsageError, exitCode);
    }
}
