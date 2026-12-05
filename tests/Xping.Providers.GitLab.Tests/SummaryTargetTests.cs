// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Summary;
using Xping.Testing.Providers;

namespace Xping.Providers.GitLab.Tests;

/// <summary>Where the Code Quality report goes on GitLab (Spec 036 §4).</summary>
public sealed class SummaryTargetTests
{
    private const string Variable = "CI_PROJECT_DIR";

    private static readonly string Directory = Path.Combine(Path.GetTempPath(), "xping-summary-target");

    private readonly GitLabAdapter _adapter = new();

    [Fact]
    public void TheSummaryTargetComesFromEnv()
    {
        SummaryTarget target = _adapter.ReadSummaryTarget(new FakeEnvironment((Variable, Directory)), 4242);

        Assert.Equal(new CodeQualityFile(Path.Join(Directory, "xping-code-quality.json")), target);
        Assert.Equal("xping-code-quality.json", GitLabAdapter.CodeQualityFileName);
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
    [InlineData("builds/acme/shop", SummaryVariableProblem.NotAbsolute)]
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
