// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Testing.Cli;

namespace Xping.Cli.Tests.Analysis;

/// <summary><c>xping analyze</c>'s command line (Spec 027 §3).</summary>
public sealed class AnalyzeCommandTests
{
    private static (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(args, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }

    [Theory]
    [InlineData("--base", "main")]
    [InlineData("--head", "feature")]
    public void TheSingleFormNeedsBaseAndHead(string option, string value)
    {
        var (exitCode, _, error) = Run("analyze", option, value);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("xping analyze --help", error, StringComparison.Ordinal);
    }

    [Fact]
    public void SarifIsNotAFormatHere()
    {
        var (exitCode, _, _) = Run("analyze", "--base", "main", "--head", "feature", "--format", "sarif");

        Assert.Equal(ExitCodes.UsageError, exitCode);
    }

    [Fact]
    public void TheCommandIsHiddenFromHelp()
    {
        var (exitCode, output, _) = Run("--help");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("check", output, StringComparison.Ordinal);
        Assert.DoesNotContain("analyze", output, StringComparison.Ordinal);
    }
}
