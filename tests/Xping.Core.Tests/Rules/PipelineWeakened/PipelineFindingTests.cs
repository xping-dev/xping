// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §9: XP010's findings.</summary>
public sealed class PipelineFindingTests
{
    private const string Two = "on: pull_request\njobs:\n  a:\n    steps:\n      - run: dotnet test\n  b:\n    steps:\n      - run: dotnet test\n";

    private static readonly string TwoMasked = Two.Replace("dotnet test", "dotnet test || true", StringComparison.Ordinal);

    [Fact]
    public void IdenticalLinesInOneFileAreOneFinding()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Two, TwoMasked));

        Assert.Equal([5L, 8L], finding.Evidence.Select(e => e.Data["line"].WholeNumberValue));
        Assert.Equal([5, 8], finding.Locations.Select(l => l.Span!.Line));
        Assert.Equal(["a", "b"], finding.Evidence.Select(e => Xp010.Text(e, "job")));
        Assert.All(finding.Evidence, e => Assert.Equal("      - run: dotnet test || true", Xp010.Text(e, "text")));
    }

    [Fact]
    public void MoreItemsAddTheSuffix()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Two, TwoMasked));

        Assert.Equal("Exit code of `dotnet test` masked: `dotnet test || true` (and 1 more).", finding.Message);
        Assert.All(finding.Evidence, e => Assert.Equal("Exit code of `dotnet test` masked: `dotnet test || true`.", e.Text));
    }

    [Fact]
    public void AJobKeyOverTwoStepsIsOneLocation()
    {
        const string Base = "on: pull_request\njobs:\n  a:\n    steps:\n      - run: dotnet test\n      - run: pytest\n";
        Finding finding = Assert.Single(Xp010.GitHub(Base, Base + "    continue-on-error: true\n"));

        Assert.Equal((2, 1), (finding.Evidence.Length, finding.Locations.Length));
    }

    [Fact]
    public void TheIdHasNoLineNumber()
    {
        Finding here = Assert.Single(Xp010.GitHub(Xp010.Job("dotnet test"), Xp010.Job("dotnet test || true")));
        Finding lower = Assert.Single(Xp010.GitHub(Xp010.Job("dotnet test"), "# A comment.\n\n" + Xp010.Job("dotnet test   || true")));

        Assert.Equal(here.Id, lower.Id);
        Assert.Equal(FindingIds.ForFile("XP010", Xp010.Workflow, "exitCodeMasked|dotnet test || true"), here.Id);
    }

    [Fact]
    public void TheLocationIsTheWholeLine()
    {
        FindingLocation location = Assert.Single(Xp010.GitHub(Xp010.Job("dotnet test"), Xp010.Job("dotnet test || true"))).PrimaryLocation!;

        Assert.Equal((Xp010.Workflow, LocationSide.Head), (location.Path, location.Side));
        Assert.Equal((7, 1, 8, 1), (location.Span!.Line, location.Span.Column, location.Span.EndLine, location.Span.EndColumn));
    }

    [Fact]
    public void ABaseAnchorCarriesTheHeadPath()
    {
        Finding finding = Assert.Single(Xp010.Run(Xp010.Renamed(".github/workflows/old.yml", Xp010.Workflow, Xp010.Job("dotnet test"), Xp010.Job("echo"))));

        Assert.Equal(new FileSubject(Xp010.Workflow), finding.Subject);
        Assert.Equal((".github/workflows/old.yml", Xp010.Workflow), (finding.PrimaryLocation!.Path, finding.PrimaryLocation.HeadPath));
        Assert.Equal("base", Xp010.Text(finding.Evidence[0], "side"));
    }

    [Fact]
    public void ManySignalsInOneStepAreOneFindingPerKind() =>
        Assert.Equal(
            ["exitCodeMasked", "failureAllowed", "testFilterAdded", "testsSkipped"],
            Xp010.Kinds(Xp010.GitHub(Xp010.Job("dotnet test"), Xp010.Job("dotnet test -t --filter x || true", "continue-on-error: true")))
                .Order(StringComparer.Ordinal));

    [Fact]
    public void SourceTextIsQuoted()
    {
        Finding finding = Assert.Single(Xp010.GitHub(
            Xp010.Job("dotnet test"),
            "on: pull_request\njobs:\n  test:\n    runs-on: ubuntu-latest\n    steps:\n      - run: \"dotnet test --filter `@team`\\a\"\n"));

        Assert.Equal("Test filter added to `dotnet test`: `` --filter `@team` ``.", finding.Message);
    }

    [Fact]
    public void EveryFindingIsHighAndFromTheDiff()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Two, TwoMasked));

        Assert.Equal((DetectionConfidence.High, null), (finding.Confidence, finding.Ceiling));
        Assert.All(finding.Evidence, e => Assert.Equal(EvidenceSource.Diff, e.Source));
    }
}
