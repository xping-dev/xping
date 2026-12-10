// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Rules.PipelineWeakened;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §8: <c>.xping.yml</c>.</summary>
public sealed class PolicyChangeTests
{
    private const string Path = ".xping.yml";
    private const string Version = "schemaVersion: 1.0\n";
    private const string BlockOne = "policy:\n  rules:\n    XP001: block\n";

    [Fact]
    public void ALoweredRuleFires()
    {
        Finding finding = Assert.Single(Changed(BlockOne, "policy:\n  rules:\n    XP001: info\n"));

        Assert.Equal("Policy for XP001 lowered from block to info; takes effect once merged.", finding.Message);
        Assert.Equal((LocationSide.Head, 4), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
        Evidence item = Assert.Single(finding.Evidence);
        Assert.Equal(
            ("XP001", "block", "info", "policy.rules.XP001", "policy.rules.XP001"),
            (Text(item, "rule"), Text(item, "oldLevel"), Text(item, "newLevel"), Text(item, "oldEntry"), Text(item, "newEntry")));
        Assert.False(item.Data["agents"].BooleanValue);
        Assert.False(item.Data.ContainsKey("scope"));
    }

    [Fact]
    public void ARemovedRuleFiresOnBase()
    {
        Finding finding = Assert.Single(Changed(BlockOne, ""));

        Assert.Equal("Policy for XP001 lowered from block to warn; takes effect once merged.", finding.Message);
        Assert.Equal((LocationSide.Base, 4), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
        Assert.False(finding.Evidence[0].Data.ContainsKey("newEntry"));
    }

    [Fact]
    public void ALoweredDefaultIsOneFindingWithAnItemPerRule()
    {
        Finding finding = Assert.Single(Changed("", "policy:\n  default: off\n"));

        RuleDescriptor[] rules = [.. RuleCatalog.All.Where(r => !r.LevelLocked).OrderBy(r => r.Id, StringComparer.Ordinal)];
        Assert.Equal(rules.Select(r => r.Id), finding.Evidence.Select(e => Text(e, "rule")));
        Assert.EndsWith($"(and {rules.Length - 1} more).", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverrideThatLowersFiresWithItsScope()
    {
        Finding finding = Assert.Single(Changed("", "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      rules:\n        XP001: info\n"));

        Assert.Equal("Policy for XP001 lowered from warn to info under `legacy/**`; takes effect once merged.", finding.Message);
        Assert.Equal(("legacy/**", "overrides[0].policy.rules.XP001"), (Text(finding.Evidence[0], "scope"), Text(finding.Evidence[0], "newEntry")));
        Assert.Equal(6, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void ARemovedRaisingOverrideFiresOnBase()
    {
        Finding finding = Assert.Single(Changed("overrides:\n  - paths: [\"a/**\", \"b/**\"]\n    policy:\n      rules:\n        XP001: block\n", ""));

        Assert.Equal("Policy for XP001 lowered from block to warn under `a/**`; takes effect once merged.", finding.Message);
        Assert.Equal((LocationSide.Base, 6), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
        Assert.Single(finding.Evidence);
    }

    [Fact]
    public void AnInsertedOverrideAnchorsOnHead()
    {
        const string Old = "overrides:\n  - paths: [\"a/**\"]\n    policy: { rules: { XP001: block } }\n";
        const string New = "overrides:\n  - paths: [\"a/**\"]\n    policy: { rules: { XP001: block } }\n  - paths: [\"a/b/**\"]\n    policy:\n      default: info\n";

        Finding finding = Assert.Single(Changed(Old, New));

        Assert.Equal((LocationSide.Head, 7), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
        Assert.Equal("overrides[1].policy.default", Text(finding.Evidence[0], "newEntry"));
        Assert.StartsWith("Policy for XP001 lowered from block to info under `a/b/**`;", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAgentsLoweringSaysAgentPRs()
    {
        Finding finding = Assert.Single(Changed("policy:\n  agents:\n    rules:\n      XP001: block\n", ""));

        Assert.Equal("Policy for XP001 lowered from block to warn for agent PRs; takes effect once merged.", finding.Message);
        Assert.True(finding.Evidence[0].Data["agents"].BooleanValue);
    }

    [Theory]
    [InlineData("", BlockOne)]
    [InlineData("policy:\n  rules:\n    XP001: info\n", "")]
    [InlineData("", "policy:\n  agents:\n    rules:\n      XP001: block\n")]
    [InlineData(BlockOne, "policy:\n  categories:\n    weakening: block\n")]
    public void ARaisedPolicyIsSilent(string old, string @new) => Assert.Empty(Changed(old, @new));

    [Fact]
    public void ALockedRuleIsNeverCompared() =>
        Assert.DoesNotContain(
            RuleIds.FailureTriage,
            Changed("", "policy:\n  default: off\n").SelectMany(f => f.Evidence).Select(e => Text(e, "rule")));

    [Fact]
    public void AMissingBaseIsTheDefaults()
    {
        Assert.Empty(Xp010.Run(Xp010.Added(Path, Version + BlockOne)));
        Assert.Equal(["policyLowered"], Xp010.Kinds(Xp010.Run(Xp010.Added(Path, Version + "policy:\n  rules:\n    XP001: off\n"))));
        Assert.Equal(["suppressionAdded"], Xp010.Kinds(Xp010.Run(Xp010.Added(Path, Version + Suppress("path", "a/**")))));
    }

    [Fact]
    public void ADeletedConfigIsComparedWithTheDefaults()
    {
        Finding deleted = Assert.Single(Xp010.Run(Xp010.Deleted(Path, Version + BlockOne)));
        Finding moved = Assert.Single(Xp010.Run(Xp010.Renamed(Path, "ci/.xping.yml", Version + BlockOne, Version + BlockOne)));

        Assert.Equal("Policy for XP001 lowered from block to warn; takes effect once merged.", deleted.Message);
        Assert.Equal((Path, "ci/.xping.yml"), (moved.PrimaryLocation!.Path, moved.PrimaryLocation.HeadPath));
    }

    [Fact]
    public void AnInvalidBaseIsNotCompared()
    {
        Assert.Empty(Changed("polcy: {}\n", "policy:\n  default: off\n"));
        Assert.Empty(Changed(BlockOne, "polcy: {}\n"));
    }

    [Fact]
    public void ANestedConfigIsNotRead() =>
        Assert.Empty(Xp010.Run(new ChangedFile(Xp010.Modified("ci/.xping.yml", Version + BlockOne, Version).File, FileRole.TestConfig)));

    [Fact]
    public void ANewPathSuppressionFires()
    {
        Finding finding = Assert.Single(Changed("", "suppressions:\n  - rules: [XP003, XP001]\n    path: \"tests/**\"\n    reason: \"Later.\"\n"));

        Assert.Equal("suppressionAdded", finding.Evidence[0].Kind);
        Assert.Equal("Suppression of XP001, XP003 on `tests/**` added; takes effect once merged.", finding.Message);
        Assert.Equal(["XP001", "XP003"], finding.Evidence[0].Data["rules"].Items.Select(r => r.TextValue));
        Assert.Equal(("tests/**", "Later."), (Text(finding.Evidence[0], "pattern"), Text(finding.Evidence[0], "reason")));
        Assert.Equal(3, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void ANewTestSuppressionIsSilent() => Assert.Empty(Changed("", Suppress("test", "A.B")));

    [Fact]
    public void AReasonEditIsSilent() => Assert.Empty(Changed(Suppress("path", "a/**"), Suppress("path", "a/**", "Another reason.")));

    [Fact]
    public void AWiderSuppressionFires() => Assert.Single(Changed(Suppress("path", "a/b/**"), Suppress("path", "a/**")));

    [Fact]
    public void ARemovedTestsGlobFires()
    {
        Finding narrower = Assert.Single(Changed("analysis:\n  tests: [\"qa/**\", \"b/**\"]\n", "analysis:\n  tests: [\"b/**\"]\n"));
        Finding gone = Assert.Single(Changed("analysis:\n  tests:\n    - \"qa/**\"\n", ""));

        Assert.Equal("Glob `qa/**` removed from analysis.tests; takes effect once merged.", narrower.Message);
        Assert.Equal((LocationSide.Head, 3), (narrower.PrimaryLocation!.Side, narrower.PrimaryLocation.Span!.Line));
        Assert.Equal((LocationSide.Base, 4), (gone.PrimaryLocation!.Side, gone.PrimaryLocation.Span!.Line));
        Assert.Equal(
            ("analysis.tests", "removed", "qa/**"),
            (Text(gone.Evidence[0], "key"), Text(gone.Evidence[0], "change"), Text(gone.Evidence[0], "pattern")));
    }

    [Fact]
    public void ARemovedSnapshotsGlobFires() =>
        Assert.Equal(
            ["**/*.verified.*", "**/__snapshots__/**"],
            Assert.Single(Changed("", "analysis:\n  snapshots: [\"**/*.snap\"]\n")).Evidence.Select(e => Text(e, "pattern")));

    [Theory]
    [InlineData("tests/**")]
    [InlineData("tests/*")]
    [InlineData("tests/**/*.golden*")]
    [InlineData("**/*.cs")]
    [InlineData("tests/CartTests.PY")]
    public void ASnapshotGlobOverTestsFires(string glob)
    {
        Finding finding = Assert.Single(Changed(Snapshots(), Snapshots(glob)));

        Assert.Equal($"Glob `{glob}` added to analysis.snapshots, so files it matches are no longer tests; takes effect once merged.", finding.Message);
        Assert.Equal((LocationSide.Head, 5), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
    }

    [Theory]
    [InlineData("**/*.approved.txt")]
    [InlineData("golden/**/*.json")]
    [InlineData("golden/data")]
    public void ASnapshotGlobForTextFilesIsSilent(string glob) => Assert.Empty(Changed(Snapshots(), Snapshots(glob)));

    [Fact]
    public void ADefaultGlobThatIsBackAnchorsOnTheRemovedKey()
    {
        Finding finding = Assert.Single(Changed(Snapshots(), ""));

        Assert.Equal((LocationSide.Base, 3), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
        Assert.Equal(["**/*.verified.*", "**/__snapshots__/**"], finding.Evidence.Select(e => Text(e, "pattern")));
    }

    [Fact]
    public void ProductionGlobsAreNotCompared() =>
        Assert.Empty(Changed("analysis:\n  production: [\"src/**\", \"lib/**\"]\n", "analysis:\n  production: [\"src/**\"]\n"));

    [Fact]
    public void OtherSectionsAreNotCompared() =>
        Assert.Empty(Changed("history:\n  window: 100\nresults: [\"a/**\"]\n", "history:\n  window: 10\ncapture:\n  rerunCommand: x\n"));

    [Theory]
    [InlineData("legacy/**", "legacy/x")]
    [InlineData("**/*.cs", "x/x.cs")]
    [InlineData("src/*/a*b.cs", "src/x/axb.cs")]
    [InlineData("README.md", "README.md")]
    public void WitnessesMatchTheirGlob(string glob, string witness) =>
        Assert.Equal(witness, PolicyChanges.Witness(GlobPattern.TryParse(glob, out _)!));

    private static IReadOnlyList<Finding> Changed(string old, string @new) => Xp010.Run(Xp010.Modified(Path, Version + old, Version + @new));

    private static string Suppress(string target, string value, string reason = "A reason.") =>
        $"suppressions:\n  - rules: [XP001]\n    {target}: \"{value}\"\n    reason: \"{reason}\"\n";

    private static string Snapshots(string? extra = null) =>
        "analysis:\n  snapshots:\n    - \"**/*.snap\"\n" + (extra is null ? string.Empty : $"    - \"{extra}\"\n");

    private static string Text(Evidence item, string key) => Xp010.Text(item, key);
}
