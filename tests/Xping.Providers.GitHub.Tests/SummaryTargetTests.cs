// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Summary;
using Xping.Testing.Providers;

namespace Xping.Providers.GitHub.Tests;

/// <summary>Where the CI summary goes on GitHub (Spec 036 §4).</summary>
public sealed class SummaryTargetTests
{
    private const string Variable = "GITHUB_STEP_SUMMARY";

    private static readonly string Directory = Path.Combine(Path.GetTempPath(), "xping-summary-target");

    private readonly GitHubAdapter _adapter = new();

    [Fact]
    public void TheSummaryTargetComesFromEnv()
    {
        string path = Path.Combine(Directory, "step_summary_1");

        SummaryTarget target = _adapter.ReadSummaryTarget(new FakeEnvironment((Variable, path)), 4242);

        Assert.Equal(new StepSummaryFile(path), target);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AMissingVariableIsNoTarget(string? value)
    {
        FakeEnvironment env = value is null ? new() : new((Variable, value));

        Assert.Equal(new NoSummaryTarget(Variable, SummaryVariableProblem.Unset), _adapter.ReadSummaryTarget(env, 4242));
    }

    [Theory]
    [InlineData("relative/summary.md", SummaryVariableProblem.NotAbsolute)]
    [InlineData("\r", SummaryVariableProblem.UnusableCharacter)]
    [InlineData("\n", SummaryVariableProblem.UnusableCharacter)]
    [InlineData("%", SummaryVariableProblem.UnusableCharacter)]
    public void ARelativeOrUnusablePathIsNoTarget(string value, SummaryVariableProblem problem)
    {
        // The unusable characters sit inside an otherwise absolute path.
        string path = problem == SummaryVariableProblem.NotAbsolute ? value : Path.Combine(Directory, "a" + value + "b");

        SummaryTarget target = _adapter.ReadSummaryTarget(new FakeEnvironment((Variable, path)), 4242);

        Assert.Equal(new NoSummaryTarget(Variable, problem), target);
    }
}
