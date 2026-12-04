// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Facts;
using Xping.Core.Rules;

namespace Xping.Cli.Tests.ReferenceDocs;

// Spec 046 §4: rule pages and the index.
public sealed class RulePagesTests
{
    public static TheoryData<string> RuleIdList => [.. RuleCatalog.All.Select(rule => rule.Id)];

    private static RuleDescriptor Rule(string id) => RuleCatalog.Find(id)!;

    [Fact]
    public void EachRuleHasAPage()
    {
        string[] paths = [.. RulePages.Render().Select(page => page.Path)];

        Assert.Equal(["rules/index.md", .. RuleCatalog.All.Select(rule => "rules/xp" + rule.Id[2..] + ".md")], paths);
    }

    [Theory]
    [MemberData(nameof(RuleIdList))]
    public void APageHasTheTitleSummaryGuideAndGeneratedSectionsInOrder(string id)
    {
        RuleDescriptor rule = Rule(id);
        string page = RulePages.Page(rule).Content;
        string[] headings = [.. Markdown.LinesOutsideFences(page).Where(line => line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal))];

        Assert.Equal(
            [$"# {id}: {Markdown.Escape(rule.Title)}", .. RuleGuides.Headings.Select(h => "## " + h), "## Configure", "## Suppress"],
            headings);
        Assert.Contains(Markdown.Escape(rule.Summary), page, StringComparison.Ordinal);
        Assert.Contains(RuleGuides.Section(id, RuleGuideSection.HowToFix), page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheIndexGroupsByCategoryInEnumOrder()
    {
        string index = RulePages.Index(RuleCatalog.All).Content;
        string[] headings = [.. index.Split('\n').Where(line => line.StartsWith("## ", StringComparison.Ordinal))];

        Assert.Equal(["## Weakening", "## Triage", "## Fingerprint", "## Review", "## Pipeline"], headings);
        Assert.Contains("| [XP001](xp001.md) | Assertion removed or weakened | warn |", index, StringComparison.Ordinal);
        Assert.True(index.IndexOf("[XP005]", StringComparison.Ordinal) < index.IndexOf("[XP006]", StringComparison.Ordinal));
    }

    [Fact]
    public void ACategoryWithNoRuleIsLeftOut()
    {
        string index = RulePages.Index([Rule("XP001")]).Content;

        Assert.DoesNotContain("## Triage", index, StringComparison.Ordinal);
    }

    [Fact]
    public void ALockedRulesPageSaysConfigCantChangeIt()
    {
        string page = RulePages.Page(Rule("XP005")).Content;

        Assert.Contains("| Default level | info (locked: .xping.yml can't change it) |", page, StringComparison.Ordinal);
        Assert.Contains("Always `info`. Naming XP005 or its category in `policy` or `overrides` is an error (XPD009).", page, StringComparison.Ordinal);
        Assert.DoesNotContain("policy:\n  rules:", page, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnlockedRulesPageShowsTheLevels()
    {
        string page = RulePages.Page(Rule("XP001")).Content;

        Assert.Contains("(`off`, `info`, `warn`, `block`)", page, StringComparison.Ordinal);
        Assert.Contains("`policy.categories.weakening`", page, StringComparison.Ordinal);
        Assert.Contains("| Reads | test changes |", page, StringComparison.Ordinal);
        Assert.Contains("| Reads | test changes; optional: history, test results, changed files |", RulePages.Page(Rule("XP002")).Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("XP005")]
    [InlineData("XP010")]
    public void AnInlineUnreachableRuleShowsOnlyTheConfigForm(string id)
    {
        string page = RulePages.Page(Rule(id)).Content;

        Assert.DoesNotContain("```csharp\n// xping:ignore", page, StringComparison.Ordinal);
        Assert.Contains("An `xping:ignore` comment can't reach this rule's findings.", page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheXP010PageSuggestsAPath()
    {
        string page = RulePages.Page(Rule("XP010")).Content;

        Assert.Contains("    path: .github/workflows/ci.yml\n", page, StringComparison.Ordinal);
        Assert.DoesNotContain("    test: ", page, StringComparison.Ordinal);
        Assert.Contains("    test: ", RulePages.Page(Rule("XP001")).Content, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(RuleIdList))]
    public void TheSuppressionExampleLoads(string id)
    {
        RuleDescriptor rule = Rule(id);
        if (rule.InlineSuppressible)
        {
            InlineSuppression inline = Assert.IsType<InlineSuppression>(InlineSuppressions.Parse(RulePages.InlineComment(rule)));
            Assert.Equal([id], inline.Rules);
            Assert.Equal(RulePages.ExampleReason, inline.Reason);
        }

        XpingConfig config = Load(RulePages.SuppressionYaml(rule));
        Suppression suppression = Assert.Single(config.Suppressions);
        Assert.Equal([id], suppression.Rules);
        Assert.Equal(RulePages.ExampleReason, suppression.Reason);
    }

    [Theory]
    [MemberData(nameof(RuleIdList))]
    public void TheConfigureExampleLoads(string id)
    {
        RuleDescriptor rule = Rule(id);
        if (rule.LevelLocked)
            return;

        Load(RulePages.ConfigureYaml(rule));
    }

    // TODO(spec): TheXP003GuideListsEveryFlakinessKeyword (every FlakinessClaims.Keywords entry in
    // XP003's guide) once Spec 030 is in main, and TheXP005GuideNamesEveryVerdictReasonAndTheFloor
    // (every verdict, every reason and FlakyRateFloor in XP005's guide) once Spec 032 is (Spec 046 §10).

    private static XpingConfig Load(string snippet)
    {
        ConfigLoadResult result = ConfigLoader.Parse("schemaVersion: \"1.0\"\n" + snippet + "\n", ".xping.yml");

        Assert.Empty(result.Diagnostics);
        return Assert.IsType<XpingConfig>(result.Config);
    }
}
