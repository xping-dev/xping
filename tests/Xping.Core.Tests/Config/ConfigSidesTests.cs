// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Rules;

namespace Xping.Core.Tests.Config;

public sealed class ConfigSidesTests
{
    private const string Version = "schemaVersion: \"1.0\"\n";
    private const string BaseLabel = "abc123:.xping.yml";
    private const string HeadPath = ".xping.yml";

    private const string BaseText = Version
        + "policy:\n  rules:\n    XP001: block\n"
        + "results: [\"base/*.trx\"]\n"
        + "history:\n  ref: base-history\n  retainDays: 30\n"
        + "analysis:\n  tests: [\"base/**\"]\n"
        + "capture:\n  rerunCommand: base\n"
        + "suppressions:\n"
        + "  - rules: [XP010]\n    path: .github/workflows/nightly.yml\n    reason: base reason\n"
        + "  - rules: [XP003]\n    test: Shop.Tests.Old\n    reason: base narrow\n";

    private const string HeadText = Version
        + "policy:\n  rules:\n    XP001: info\n"
        + "results: [\"head/*.trx\"]\n"
        + "history:\n  ref: head-history\n  retainDays: 10\n"
        + "analysis:\n  tests: [\"head/**\"]\n"
        + "capture:\n  rerunCommand: head\n"
        + "suppressions:\n"
        + "  - rules: [XP003]\n    test: Shop.Tests.New\n    reason: head narrow\n";

    private static ConfigSides Sides(string? baseText, string? headText)
    {
        (ConfigSides? sides, IReadOnlyList<Diagnostic> diagnostics) = ConfigSides.ForPullRequest(baseText, BaseLabel, headText, HeadPath);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.NotNull(sides);
        return sides;
    }

    [Fact]
    public void ConfigSidesTakeHistoryAndAnalysisFromBase()
    {
        ConfigSides sides = Sides(BaseText, HeadText);

        Assert.Equal("base-history", sides.History.Ref);
        Assert.Equal(30, sides.History.RetainDays);
        Assert.Equal("base/**", Assert.Single(sides.Analysis.Tests!).Pattern);
    }

    [Fact]
    public void ConfigSidesTakeSuppressionsResultsAndCaptureFromHead()
    {
        ConfigSides sides = Sides(BaseText, HeadText);

        Assert.Equal("head/*.trx", Assert.Single(sides.Results).Pattern);
        Assert.Equal("head", sides.Capture.RerunCommand);
        AppliedSuppression applied = Assert.Single(sides.Suppressions);
        Assert.Equal(new TestTarget("Shop.Tests.New"), applied.Suppression.Target);
    }

    [Fact]
    public void PolicyComesFromBothSides()
    {
        ConfigSides sides = Sides(BaseText, HeadText);

        Assert.Equal(2, sides.PolicySides.Count);
        Assert.Equal(PolicyLevel.Block, sides.PolicySides[0].Policy.Base.Rules["XP001"]);
        Assert.Equal(PolicyLevel.Info, sides.PolicySides[1].Policy.Base.Rules["XP001"]);
    }

    [Fact]
    public void AnInvalidHeadGivesNoSides()
    {
        (ConfigSides? sides, IReadOnlyList<Diagnostic> diagnostics) =
            ConfigSides.ForPullRequest(BaseText, BaseLabel, Version + "polcy: {}\n", HeadPath);

        Assert.Null(sides);
        Diagnostic error = Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(DiagnosticCodes.ConfigInvalid, error.Code);
        Assert.Equal(HeadPath, error.File);
    }

    [Fact]
    public void AMissingBaseFileMeansDefaults()
    {
        (ConfigSides? sides, IReadOnlyList<Diagnostic> diagnostics) = ConfigSides.ForPullRequest(null, BaseLabel, HeadText, HeadPath);

        Assert.Empty(diagnostics);
        Assert.Same(XpingConfig.Default, sides!.Base);
        Assert.Equal(HistoryConfig.Default, sides.History);
        Assert.Equal(2, sides.PolicySides.Count);
    }

    [Fact]
    public void AnInvalidBaseFileMeansDefaultsWithAWarning()
    {
        const string broken = Version + "polcy: {}\npolicy:\n  default: warm\n";

        (ConfigSides? sides, IReadOnlyList<Diagnostic> diagnostics) = ConfigSides.ForPullRequest(broken, BaseLabel, HeadText, HeadPath);

        Assert.NotNull(sides);
        Assert.Same(XpingConfig.Default, sides.Base);
        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, d =>
        {
            Assert.Equal(DiagnosticCodes.BaseConfigUnusable, d.Code);
            Assert.Equal(DiagnosticSeverity.Warning, d.Severity);
            Assert.Equal(BaseLabel, d.File);
            Assert.NotNull(d.Line);
        });
        Assert.StartsWith("unknown key 'polcy' at the root", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.StartsWith("'warm' is not a level", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABaseOfAnotherMajorIsAWarning()
    {
        (ConfigSides? sides, IReadOnlyList<Diagnostic> diagnostics) =
            ConfigSides.ForPullRequest("schemaVersion: \"2.0\"\n", BaseLabel, HeadText, HeadPath);

        Assert.NotNull(sides);
        Diagnostic warning = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.BaseConfigUnusable, warning.Code);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("'2.0' is not supported", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IdenticalTextGivesOnePolicySide()
    {
        Assert.Single(Sides(HeadText, HeadText).PolicySides);
        Assert.Single(Sides(null, null).PolicySides);
        Assert.Single(ConfigSides.Single(XpingConfig.Default).PolicySides);
    }

    [Fact]
    public void ASingleFileAppliesEverySuppression()
    {
        ConfigSides sides = Sides(BaseText, BaseText);

        Assert.Equal(2, sides.Suppressions.Count);
        Assert.All(sides.Suppressions, s => Assert.True(s.InBase));
    }

    [Fact]
    public void EditingAReasonKeepsAWideSuppression()
    {
        string head = Version + "suppressions:\n"
            + "  - rules: [XP010]\n    path: .github/workflows/nightly.yml\n    reason: head reason\n";

        AppliedSuppression applied = Assert.Single(Sides(BaseText, "# moved down\n" + head).Suppressions);

        Assert.True(applied.InBase);
        Assert.Equal("head reason", applied.Suppression.Reason);
        Assert.Equal(4, applied.Suppression.Line);
    }

    [Fact]
    public void RuleOrderDoesNotChangeTheKey()
    {
        string baseText = Version + "suppressions:\n  - rules: [XP010, XP009]\n    path: \"ci/**\"\n    reason: r\n";
        string headText = Version + "suppressions:\n  - rules: [XP009, XP010, XP009]\n    path: \"ci/**\"\n    reason: r\n";

        Assert.True(Assert.Single(Sides(baseText, headText).Suppressions).InBase);
    }

    [Fact]
    public void ANarrowHeadSuppressionApplies()
    {
        AppliedSuppression applied = Assert.Single(Sides(null, HeadText).Suppressions);

        Assert.Equal(new TestTarget("Shop.Tests.New"), applied.Suppression.Target);
    }

    [Fact]
    public void AWideHeadSuppressionWaitsForMerge()
    {
        string head = Version + "suppressions:\n  - rules: [XP010]\n    path: \".github/**\"\n    reason: new in the PR\n";

        Assert.Empty(Sides(null, head).Suppressions);
    }

    [Fact]
    public void APathSuppressionWithoutAStarIsWide()
    {
        string head = Version + "suppressions:\n  - rules: [XP010]\n    path: .xping.yml\n    reason: hide my policy change\n";

        Assert.Empty(Sides(Version, head).Suppressions);
    }

    [Fact]
    public void ANewTestSuppressionIsMarkedNotInBase()
    {
        string head = BaseText.Replace("base narrow", "edited", StringComparison.Ordinal)
            + "  - rules: [XP003]\n    test: Shop.Tests.Gone\n    reason: deleted on purpose\n";

        IReadOnlyList<AppliedSuppression> applied = Sides(BaseText, head).Suppressions;

        Assert.Equal(3, applied.Count);
        Assert.False(applied.Single(s => s.Suppression.Target == new TestTarget("Shop.Tests.Gone")).InBase);
        Assert.True(applied.Single(s => s.Suppression.Target == new TestTarget("Shop.Tests.Old")).InBase);
    }

    [Fact]
    public void AWideSuppressionRemovedInHeadStopsApplying()
    {
        string head = Version + "suppressions:\n  - rules: [XP003]\n    test: Shop.Tests.Old\n    reason: kept\n";

        AppliedSuppression applied = Assert.Single(Sides(BaseText, head).Suppressions);

        Assert.IsType<TestTarget>(applied.Suppression.Target);
    }
}
