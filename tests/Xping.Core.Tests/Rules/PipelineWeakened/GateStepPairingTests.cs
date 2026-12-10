// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §4, §5.4: which base step a head step is.</summary>
public sealed class GateStepPairingTests
{
    private const string Nightly = "{ schedule: [{ cron: 0 3 * * * }] }";
    private const string Tests = ".github/workflows/tests.yml";

    [Fact]
    public void SameJobAndCommandPairFirst()
    {
        // The unchanged step keeps its pair, so the edited one is the one with the new filter.
        Finding finding = Assert.Single(Xp010.GitHub(
            Jobs("a: [dotnet test A, dotnet test B]"),
            Jobs("a: [dotnet test B, dotnet test A --filter x]")));

        Assert.Equal("Test filter added to `dotnet test A`: `--filter x`.", finding.Message);
    }

    [Fact]
    public void AChangedCommandPairsByJobAndRunner() =>
        Assert.Equal(["testFilterAdded"], Xp010.Kinds(Xp010.GitHub(Jobs("a: [dotnet test]"), Jobs("a: [dotnet test --filter x]"))));

    [Fact]
    public void AnInsertedStepDoesNotTakeAnEditedStepsPair() =>
        Assert.Equal(
            ["Test filter added to `dotnet test Shop.slnx -c Release`: `--filter x`."],
            Xp010.GitHub(
                Jobs("a: [dotnet test Shop.slnx -c Release]"),
                Jobs("a: [dotnet test --list-tests, dotnet test Shop.slnx -c Release --filter x]")).Select(f => f.Message));

    [Fact]
    public void ARenamedJobPairsByCommand() =>
        Assert.Empty(Xp010.GitHub(Jobs("a: [dotnet test]"), Jobs("b: [dotnet test]")));

    [Fact]
    public void ARenamedJobWithAnotherCommandIsRemoved() =>
        Assert.Equal(["testStepRemoved"], Xp010.Kinds(Xp010.GitHub(Jobs("a: [dotnet test]"), Jobs("b: [dotnet test --filter x]"))));

    [Fact]
    public void AStepMovedToAnotherFilePairs() =>
        Assert.Empty(Xp010.Run(
            Xp010.Modified(Xp010.Workflow, Jobs("a: [dotnet test]"), Jobs("a: [dotnet build]")),
            Xp010.Added(Tests, Jobs("b: [dotnet test]"))));

    [Fact]
    public void AStepWeakenedAsItMovesIsReportedWhereItIs()
    {
        Finding finding = Assert.Single(Xp010.Run(
            Xp010.Deleted(Xp010.Workflow, Xp010.Job("dotnet test")),
            Xp010.Added(Tests, Xp010.Job("dotnet test", step: "continue-on-error: true"))));

        Assert.Equal(("failureAllowed", new FileSubject(Tests)), (finding.Evidence[0].Kind, finding.Subject));
    }

    [Fact]
    public void AStepMovedToANightlyOnlyWorkflowIsRemoved()
    {
        Finding finding = Assert.Single(Xp010.Run(
            Xp010.Modified(Xp010.Workflow, Jobs("a: [dotnet test]"), Jobs("a: [dotnet build]")),
            Xp010.Added(Tests, Jobs("b: [dotnet test]", Nightly))));

        Assert.Equal(("testStepRemoved", new FileSubject(Xp010.Workflow)), (finding.Evidence[0].Kind, finding.Subject));
    }

    [Fact]
    public void AStepMovedBetweenNightlyWorkflowsPairs() =>
        Assert.Empty(Xp010.Run(
            Xp010.Deleted(Xp010.Workflow, Jobs("a: [dotnet test]", Nightly)),
            Xp010.Added(Tests, Jobs("a: [dotnet test]", Nightly))));

    [Fact]
    public void AStepMovedToAnAzureFileWithoutPullRequestsIsRemoved() =>
        Assert.Equal(["testStepRemoved"], Xp010.Kinds(Xp010.Run(
            Xp010.Deleted(Xp010.Workflow, Jobs("a: [dotnet test]")),
            Xp010.Added(Xp010.AzurePipelines, "pr: none\nsteps:\n  - script: dotnet test\n"))));

    [Fact]
    public void PassFourGoesByPath()
    {
        // Two removed steps and one new one: the first file's step is the one that moved.
        Finding finding = Assert.Single(Xp010.Run(
            Xp010.Deleted(".github/workflows/b.yml", Jobs("x: [dotnet test]")),
            Xp010.Deleted(".github/workflows/a.yml", Jobs("x: [dotnet test]")),
            Xp010.Added(".github/workflows/c.yml", Jobs("x: [dotnet test]"))));

        Assert.Equal(new FileSubject(".github/workflows/b.yml"), finding.Subject);
    }

    [Fact]
    public void ASecondTestCommandInAStepIsCompared()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Xp010.Job("dotnet test A\ndotnet test B"), Xp010.Job("dotnet test A\ndotnet test B --filter x")));

        Assert.Equal("Test filter added to `dotnet test B`: `--filter x`.", finding.Message);
        Assert.Equal(8, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void AnUnpairedHeadCommandIsComparedWithNothing() =>
        Assert.Empty(Xp010.GitHub(Xp010.Job("dotnet test A"), Xp010.Job("dotnet test A\ndotnet test B || true\npytest -k x")));

    [Fact]
    public void AnUnpairedBaseStepIsRemoved()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Jobs("a: [dotnet test, pytest]"), Jobs("a: [dotnet test]")));

        Assert.Equal("Test step `pytest` removed.", finding.Message);
        Assert.Equal((LocationSide.Base, 6), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
    }

    [Fact]
    public void ANewStepIsNeverCompared() =>
        Assert.Empty(Xp010.GitHub(Jobs("a: [dotnet test]"), Jobs("a: [dotnet test, dotnet test --filter x || true]")));

    [Fact]
    public void AnAddedWorkflowFiresNothing() =>
        Assert.Empty(Xp010.Run(Xp010.Added(Xp010.Workflow, Xp010.Job("dotnet test || true", step: "if: false"))));

    [Fact]
    public void AWorkflowRenamedOutOfItsFolderRemovesItsSteps()
    {
        string text = Jobs("a: [dotnet test]");
        Finding finding = Assert.Single(Xp010.Run(Xp010.Renamed(Xp010.Workflow, "ci.yml.disabled", text, text)));

        Assert.Equal("testStepRemoved", finding.Evidence[0].Kind);
        Assert.Equal((Xp010.Workflow, "ci.yml.disabled"), (finding.PrimaryLocation!.Path, finding.PrimaryLocation.HeadPath));
    }

    [Fact]
    public void AWorkflowRenamedInPlaceIsSilent()
    {
        string text = Jobs("a: [dotnet test]");

        Assert.Empty(Xp010.Run(Xp010.Renamed(Xp010.Workflow, Tests, text, text)));
    }

    [Fact]
    public void ADeletedWorkflowRemovesItsSteps()
    {
        Finding finding = Assert.Single(Xp010.Run(Xp010.Deleted(Xp010.Workflow, Jobs("a: [dotnet test]"))));

        Assert.Equal("testStepRemoved", finding.Evidence[0].Kind);
        Assert.Null(finding.PrimaryLocation!.HeadPath);
    }

    // A workflow from `job: [command, …]` lines, one step per command.
    private static string Jobs(string job, string on = "pull_request")
    {
        string[] parts = job.Split(": [", 2);
        string steps = string.Concat(parts[1].TrimEnd(']').Split(", ").Select(c => $"      - run: {c}\n"));
        return $"on: {on}\njobs:\n  {parts[0]}:\n    steps:\n{steps}";
    }
}
