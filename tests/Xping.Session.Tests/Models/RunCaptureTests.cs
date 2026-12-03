// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Runs;

namespace Xping.Session.Tests.Models;

public sealed class RunCaptureTests
{
    [Theory]
    [InlineData(CiProvider.GitHub, "GITHUB_RUN_ID", 2)]
    [InlineData(CiProvider.GitLab, "CI_PIPELINE_ID", null)]
    [InlineData(CiProvider.AzureDevOps, "BUILD_BUILDID", null)]
    public void RunCaptureReadsEachProvidersRunIdAndAttempt(CiProvider provider, string runIdVariable, int? attempt)
    {
        RunContext? run = RunCapture.Capture(provider, Variables((runIdVariable, " 123 "), ("GITHUB_RUN_ATTEMPT", "2")));

        Assert.Equal(new RunContext { Provider = provider, RunId = "123", RunAttempt = attempt }, run);
    }

    [Fact]
    public void NoProviderIsNoRun() =>
        Assert.Null(RunCapture.Capture(null, Variables(("GITHUB_RUN_ID", "1"))));

    [Fact]
    public void ABlankValueIsAbsent() =>
        Assert.Null(RunCapture.Capture(CiProvider.GitLab, Variables(("CI_PIPELINE_ID", "  ")))!.RunId);

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("two")]
    [InlineData("1.5")]
    public void AnAttemptThatIsNotAPositiveIntegerIsAbsent(string value) =>
        Assert.Null(RunCapture.Capture(CiProvider.GitHub, Variables(("GITHUB_RUN_ATTEMPT", value)))!.RunAttempt);

    private static Func<string, string?> Variables(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value;
}
