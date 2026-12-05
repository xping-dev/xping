// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Summary;
using Xping.Testing.Providers;

namespace Xping.Providers.AzureDevOps.Tests;

/// <summary>Where the build summary goes on Azure DevOps (Spec 036 §4).</summary>
public sealed class SummaryTargetTests
{
    private const string Variable = "AGENT_TEMPDIRECTORY";

    private static readonly string Directory = Path.Combine(Path.GetTempPath(), "xping-summary-target");

    private readonly AzureDevOpsAdapter _adapter = new();

    [Fact]
    public void TheSummaryTargetComesFromEnv()
    {
        SummaryTarget target = _adapter.ReadSummaryTarget(new FakeEnvironment((Variable, Directory)), 4242);

        Assert.Equal(new UploadedSummaryFile(Path.Join(Directory, "xping", "4242", "Xping.md")), target);
        Assert.Equal("Xping.md", AzureDevOpsAdapter.SummaryFileName);
    }

    [Fact]
    public void TwoProcessesGetTwoFiles()
    {
        var env = new FakeEnvironment((Variable, Directory));

        Assert.NotEqual(_adapter.ReadSummaryTarget(env, 1), _adapter.ReadSummaryTarget(env, 2));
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
    [InlineData("_temp", SummaryVariableProblem.NotAbsolute)]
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
