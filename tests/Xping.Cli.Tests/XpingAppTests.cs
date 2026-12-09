// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Hosting;
using Xping.Cli.Tests.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Testing.Cli;

namespace Xping.Cli.Tests;

public sealed class XpingAppTests
{
    private static (int ExitCode, string Output, string Error) Run(params string[] args) =>
        RunIn(new FakeWorkspace(Path.Combine(Path.GetTempPath(), "xping-no-such-dir-" + Guid.NewGuid().ToString("N"))), args);

    private static (int ExitCode, string Output, string Error) RunIn(IWorkspace workspace, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(
            args, output, error, configureServices: services => services.AddSingleton(workspace));
        return (exitCode, output.ToString(), error.ToString());
    }

    [Fact]
    public void ConfigDiagnosticsAreNamedFromTheRepoRoot()
    {
        string root = Directory.CreateTempSubdirectory("xping-cli-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, ".xping.yml"), "schemaVersion: \"1.0\"\npolcy:\n  default: warn\n");
            var workspace = new FakeWorkspace(Path.Combine(root, "src"), root, ".xping.yml", "legacy/.xping.yml");

            // record gates on CI before it reads config (Spec 040 §4.2); backfill still loads it first.
            var (exitCode, _, error) = RunIn(workspace, "backfill");

            Assert.Equal(ExitCodes.InputError, exitCode);
            Assert.Equal(
                [
                    "legacy/.xping.yml: ignored: Xping reads only the root `.xping.yml`; move per-folder policy into `overrides`",
                    ".xping.yml:2:1: unknown key 'polcy' at the root; did you mean 'policy'?",
                ],
                error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AGitFailureOtherThanNoRepoIsAnInputError()
    {
        var workspace = new FakeWorkspace(Path.GetTempPath())
        {
            GitFailure = "git rev-parse --show-toplevel failed with exit code 128: fatal: detected dubious ownership in repository at '/repo'",
        };

        var (exitCode, _, error) = RunIn(workspace, "backfill");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("cannot locate .xping.yml: git rev-parse --show-toplevel failed", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fatal: not a git repository (or any of the parent directories): .git", true)]
    [InlineData("fatal: not a git repository (or any parent up to mount point /)\nStopping at filesystem boundary (GIT_DISCOVERY_ACROSS_FILESYSTEM not set).", true)]
    [InlineData("fatal: detected dubious ownership in repository at '/repo'", false)]
    [InlineData("fatal: this operation must be run in a work tree", false)]
    [InlineData("", false)]
    public void OnlyNotAGitRepositoryMeansOutsideARepo(string error, bool outside) =>
        Assert.Equal(outside, GitWorkspace.IsOutsideRepository(error));

    [Theory]
    [InlineData("History can't be verified outside CI", "history", "verify", "--provider", "none", "--history-ref", "xping-history", "--verbose")]
    [InlineData("history repair runs only in CI", "history", "repair", "--provider", "none", "--dry-run", "--verbose")]
    public void HistoryCommandsWithProviderNoneRefuseBeforeReadingHistory(string message, params string[] args)
    {
        var (exitCode, output, error) = Run(args);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(message, error, StringComparison.Ordinal);
        Assert.Empty(output);
    }

    [Theory]
    [InlineData("compact", "--retain-days", "0")]
    [InlineData("compact", "--history-ref", "HEAD")]
    [InlineData("record", "--config", ".xping.yml")]
    [InlineData("record", "--no-push")]
    [InlineData("check", "--history-ref", "xping-history")]
    public void ConfigOptionsThatAreGoneOrBadAreUsageErrors(params string[] args)
    {
        var (exitCode, _, _) = Run(args);

        Assert.Equal(ExitCodes.UsageError, exitCode);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("check", "--results", "a.xml", "b.trx", "--base", "main")]
    [InlineData("check", "--env", "windows-pg16", "--no-comment", "--provider", "none")]
    [InlineData("check", "--local", "--agent", "--format", "json")]
    public void CheckOutsideARepoIsXPD017(params string[] args)
    {
        var (exitCode, _, error) = Run(args);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("not in a git repository", error, StringComparison.Ordinal);
        Assert.DoesNotContain(DiagnosticCodes.ConfigInvalid, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("compact", "--retain-days", "90")]
    [InlineData("backfill", "--since", "2026-11-01", "--max-runs", "50")]
    [InlineData("init", "--provider", "azure-devops", "--dry-run")]
    [InlineData("skills", "install", "--path", ".claude/skills")]
    public void EveryCommandParsesItsOptionsAndReportsNotImplemented(params string[] args)
    {
        var (exitCode, _, error) = Run(args);

        Assert.Equal(ExitCodes.NotImplemented, exitCode);
        Assert.Contains("not implemented", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("record", "--env", "  ")]
    [InlineData("record", "--env", "net8/pg 100%")]
    [InlineData("record", "--results", "TestResults/*.trx", "--fan-in", "--sarif", "base.sarif", "--history-ref", "xping-history")]
    public void RecordParsesItsOptionsAndRefusesOutsideCi(params string[] args)
    {
        // Valid values parse; the run is refused before anything else (Spec 040 §4.1).
        var (exitCode, _, error) = Run([.. args, "--provider", "none"]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("record runs only in CI: --provider none turns CI off.", error, StringComparison.Ordinal);
        Assert.DoesNotContain(DiagnosticCodes.ConfigInvalid, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("check", "a\u0001b")]
    [InlineData("record", "a\u007Fb")]
    [InlineData("check", "line\nbreak")]
    public void ABadEnvValueIsAUsageError(string command, string value)
    {
        var (exitCode, _, error) = Run(command, "--env", value);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains($"{DiagnosticCodes.ConfigInvalid}: --env contains a control character.", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEnvValueOver256CodeUnitsIsAUsageError()
    {
        var (exitCode, _, error) = Run("record", "--env", new string('a', 257));

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains($"{DiagnosticCodes.ConfigInvalid}: --env is 257 characters long; the most is 256.", error, StringComparison.Ordinal);

        // 256 parses: the run then stops at the CI gate (Spec 040 §4.1), not at the parser.
        Assert.Equal(ExitCodes.InputError, Run("record", "--env", new string('a', 256), "--provider", "none").ExitCode);
    }

    [Theory]
    [InlineData("fingerprint")]
    [InlineData("skills")]
    [InlineData("check", "--format", "xml")]
    [InlineData("check", "--no-such-option")]
    [InlineData("compact", "--retain-days", "many")]
    [InlineData("init", "--provider", "jenkins")]
    [InlineData("frobnicate")]
    public void ABadCommandLineIsAUsageError(params string[] args)
    {
        var (exitCode, _, error) = Run(args);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--help` for usage.", error, StringComparison.Ordinal);
    }

    [Fact]
    public void HelpListsEveryCommand()
    {
        var (exitCode, output, _) = Run("--help");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.All(
            ["check", "record", "compact", "backfill", "init", "fingerprint", "skills"],
            command => Assert.Contains("  " + command + " ", output, StringComparison.Ordinal));
    }

    [Fact]
    public void VersionPrintsTheRepositoryVersion()
    {
        var (exitCode, output, _) = Run("--version");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.StartsWith("2.0.0-alpha.1", output, StringComparison.Ordinal);
    }
}
