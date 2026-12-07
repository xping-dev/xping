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

    [Theory]
    [InlineData("--repo", "clone")]
    [InlineData("--base", "main")]
    [InlineData("--head", "feature")]
    [InlineData("--agent")]
    [InlineData("--format", "json")]
    public void ManifestAndSingleFormOptionsDontMix(string option, string? value = null)
    {
        string[] args = value is null ? [option] : [option, value];
        var (exitCode, _, error) = Run(["analyze", "--manifest", "m.jsonl", "--output", "out", .. args]);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains($"--manifest can't be used with {option}", error, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestNeedsAnOutputDirectory()
    {
        var (exitCode, _, error) = Run("analyze", "--manifest", "m.jsonl");

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--manifest needs --output", error, StringComparison.Ordinal);
    }

    [Fact]
    public void SkipExistingNeedsAManifest()
    {
        var (exitCode, _, error) = Run("analyze", "--base", "main", "--head", "feature", "--skip-existing");

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--skip-existing needs --manifest", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--manifest", "m.jsonl", "--output", "results", "--facts", "results")]
    [InlineData("--manifest", "m.jsonl", "--output", "Results/", "--facts", "results")]
    [InlineData("--manifest", "m.jsonl", "--output", "a/../results", "--facts", "results")]
    [InlineData("--base", "main", "--head", "feature", "--output", "dump/facts.json", "--facts", "dump")]
    [InlineData("--base", "main", "--head", "feature", "--output", "DUMP/Pairs.json", "--facts", "dump")]
    public void FactsAndOutputMustDiffer(params string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var (exitCode, _, error) = Run(["analyze", .. args]);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--facts", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInvalidManifestRunsNothing()
    {
        string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "xping-analyze-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string manifest = Path.Combine(directory, "m.jsonl");
            File.WriteAllText(manifest, "{\"id\":\"ok\",\"repo\":\".\",\"base\":\"a\",\"head\":\"b\"}\n{\"id\":\"bad\",\"haed\":\"x\"}\n");
            string output = Path.Combine(directory, "out");

            var (exitCode, stdout, error) = Run("analyze", "--manifest", manifest, "--output", output);

            Assert.Equal(ExitCodes.InputError, exitCode);
            Assert.Empty(stdout);
            Assert.Contains($"XPD045 {manifest}:2: ", error, StringComparison.Ordinal);
            Assert.False(Directory.Exists(output));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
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
