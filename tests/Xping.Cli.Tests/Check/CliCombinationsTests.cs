// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Hosting;
using Xping.Cli.Tests.Hosting;
using Xping.Core;
using Xping.Testing.Cli;

namespace Xping.Cli.Tests.Check;

/// <summary>Spec 039 §3: the option combinations <c>check</c> refuses before anything runs.</summary>
public sealed class CliCombinationsTests
{
    private static (int ExitCode, string Error) Run(params string[] args)
    {
        // A folder that doesn't exist: anything that got past parsing would fail with exit 2, not 64.
        IWorkspace workspace = new FakeWorkspace(Path.Combine(Path.GetTempPath(), "xping-no-such-dir-" + Guid.NewGuid().ToString("N")));
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(["check", .. args], output, error, configureServices: services => services.AddSingleton(workspace));
        return (exitCode, error.ToString());
    }

    [Theory]
    [InlineData("--provider", "github")]
    [InlineData("--provider", "none")]
    [InlineData("--env", "linux-pg16")]
    [InlineData("--no-comment")]
    public void ProviderEnvAndNoCommentWithLocalExit64(params string[] option)
    {
        ArgumentNullException.ThrowIfNull(option);
        var (exitCode, error) = Run(["--local", .. option]);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains($"{option[0]} can't be used with --local", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--agent")]
    [InlineData("--agent", "--base", "main")]
    [InlineData("--local", "false", "--agent")]
    public void AgentWithoutLocalExits64(params string[] args)
    {
        var (exitCode, error) = Run(args);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--agent needs --local", error, StringComparison.Ordinal);
    }
}
