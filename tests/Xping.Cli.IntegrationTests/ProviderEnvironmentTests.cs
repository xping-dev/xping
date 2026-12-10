// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests;

/// <summary>The runner's CI variables never reach a child process a test starts (Spec 008 §13).</summary>
public sealed class ProviderEnvironmentTests
{
    [Fact]
    public async Task XpingProcessStripsProviderVariables()
    {
        using var directory = new TempDirectory();
        string? before = Environment.GetEnvironmentVariable("GITHUB_ACTIONS");

        // What Xping's own CI sets. Every other test starts its children through XpingProcess too, so
        // none of them sees this either; in-process tests read a fake environment.
        Environment.SetEnvironmentVariable("GITHUB_ACTIONS", "true");
        try
        {
            var (exitCode, _, error) = await XpingProcess.RunAsync(directory.Path, "backfill", "--verbose");

            // Refused by the write gate: no CI run detected (Spec 052 §4.2).
            Assert.Equal(ExitCodes.InputError, exitCode);
            Assert.Contains("No CI provider detected", error, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUB_ACTIONS", before);
        }
    }

    [Fact]
    public async Task AVariableATestSetsReachesTheChild()
    {
        using var directory = new TempDirectory();
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GITHUB_ACTIONS"] = "true",
            ["GITHUB_SERVER_URL"] = "https://github.com",
            ["GITHUB_REPOSITORY"] = "octo/app",
            ["GITHUB_EVENT_NAME"] = "push",
            ["GITHUB_REF_TYPE"] = "branch",
            ["GITHUB_REF_NAME"] = "main",
        };

        var (exitCode, _, error) = await XpingProcess.RunAsync(directory.Path, environment, "backfill", "--verbose");

        // Detected, then refused by the write gate: no writer credential (Spec 052 §4.2).
        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("CI provider: GitHub, event Push, repository octo/app", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GITHUB_TOKEN", true)]
    [InlineData("RUNNER_OS", true)]
    [InlineData("CI_JOB_TOKEN", true)]
    [InlineData("GITLAB_CI", true)]
    [InlineData("TF_BUILD", true)]
    [InlineData("SYSTEM_ACCESSTOKEN", true)]
    [InlineData("BUILD_BUILDID", true)]
    [InlineData("AGENT_OS", true)]
    [InlineData("XPING_HISTORY_TOKEN", true)]
    [InlineData("ImageOS", true)]
    [InlineData("PATH", false)]
    [InlineData("HOME", false)]
    [InlineData("DOTNET_ROOT", false)]
    public void CiVariablesNameEveryProviderPrefix(string name, bool stripped) =>
        Assert.Equal(stripped, CiVariables.IsCiVariable(name));
}
