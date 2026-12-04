// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.RegularExpressions;
using Xping.Core.Rules;

namespace Xping.Core.Tests.Rules;

public sealed class RuleCatalogTests
{
    [Fact]
    public void TheCatalogHasOneDescriptorPerRuleId() =>
        Assert.Equal(RuleIds.All, RuleCatalog.All.Select(rule => rule.Id));

    [Fact]
    public void RuleIdsAreSequentialFromXP001()
    {
        string[] expected = [.. Enumerable.Range(1, RuleCatalog.All.Count)
            .Select(n => "XP" + n.ToString("D3", CultureInfo.InvariantCulture))];

        Assert.Equal(expected, RuleCatalog.All.Select(rule => rule.Id));
    }

    [Fact]
    public void SlugsAreUniqueKebabCase()
    {
        Assert.All(RuleCatalog.All, rule => Assert.Matches(new Regex("^[a-z0-9]+(-[a-z0-9]+)*$"), rule.Slug));
        Assert.Equal(RuleCatalog.All.Count, RuleCatalog.All.Select(rule => rule.Slug).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void TitlesAreShortSentenceCase() =>
        Assert.All(RuleCatalog.All, rule =>
        {
            Assert.InRange(rule.Title.Length, 1, 60);
            Assert.True(char.IsUpper(rule.Title[0]), rule.Title);
            Assert.False(rule.Title.EndsWith('.'), rule.Title);
            Assert.DoesNotContain(rule.Title[1..].Split(' '), word => word.Length > 1 && char.IsUpper(word[0]));
        });

    [Fact]
    public void NoRuleDefaultsToOff() =>
        Assert.DoesNotContain(RuleCatalog.All, rule => rule.DefaultLevel == PolicyLevel.Off);

    [Fact]
    public void OnlyXP005IsLevelLocked() =>
        Assert.Equal([RuleIds.FailureTriage], RuleCatalog.All.Where(rule => rule.LevelLocked).Select(rule => rule.Id));

    [Fact]
    public void FindLooksUpADescriptorById()
    {
        Assert.Same(RuleCatalog.All[9], RuleCatalog.Find("XP010"));
        Assert.Null(RuleCatalog.Find("xp010"));
    }

    // Spec 004 §3.3, row by row: inputs as "required · optional".
    [Theory]
    [InlineData("XP001", "assertion-removed", "Assertion removed or weakened", RuleCategory.Weakening, PolicyLevel.Warn, false, "testChanges", "")]
    [InlineData("XP002", "timeout-loosened", "Timeout loosened", RuleCategory.Weakening, PolicyLevel.Warn, false, "testChanges", "baselines, results, changedFiles")]
    [InlineData("XP003", "test-skipped", "Test skipped, disabled or deleted", RuleCategory.Weakening, PolicyLevel.Warn, false, "testChanges", "baselines, pullRequestText, changedFiles")]
    [InlineData("XP004", "sut-mocked", "Class under test mocked", RuleCategory.Weakening, PolicyLevel.Warn, false, "testChanges", "")]
    [InlineData("XP005", "failure-triage", "Failing test triage", RuleCategory.Triage, PolicyLevel.Info, true, "results", "baselines, testChanges, changedFiles")]
    [InlineData("XP006", "fingerprint-duplicated", "Fingerprint duplicated", RuleCategory.Fingerprint, PolicyLevel.Warn, false, "testChanges, fingerprintSearch", "")]
    [InlineData("XP007", "fingerprint-changed", "Fingerprint changed", RuleCategory.Fingerprint, PolicyLevel.Warn, false, "testChanges, fingerprintSearch, changedFiles", "")]
    [InlineData("XP008", "fingerprint-missing", "Test without a fingerprint", RuleCategory.Fingerprint, PolicyLevel.Info, false, "testChanges", "")]
    [InlineData("XP009", "expectation-changed", "Expected value changed", RuleCategory.Review, PolicyLevel.Info, false, "testChanges, changedFiles", "")]
    [InlineData("XP010", "pipeline-weakened", "Test pipeline weakened", RuleCategory.Pipeline, PolicyLevel.Warn, false, "changedFiles", "")]
    public void TheCatalogMatchesTheBreakdownTable(
        string id, string slug, string title, RuleCategory category, PolicyLevel level, bool locked, string required, string optional)
    {
        ArgumentNullException.ThrowIfNull(required);
        ArgumentNullException.ThrowIfNull(optional);
        RuleDescriptor rule = Assert.Single(RuleCatalog.All, rule => rule.Id == id);

        Assert.Equal(slug, rule.Slug);
        Assert.Equal(title, rule.Title);
        Assert.Equal(category, rule.Category);
        Assert.Equal(level, rule.DefaultLevel);
        Assert.Equal(locked, rule.LevelLocked);
        Assert.Equal(Names(required), Names(rule.Inputs.Where(input => input.Required)));
        Assert.Equal(Names(optional), Names(rule.Inputs.Where(input => !input.Required)));
    }

    private static string[] Names(string list) =>
        list.Split(", ", StringSplitOptions.RemoveEmptyEntries);

    private static string[] Names(IEnumerable<RuleInputRequirement> inputs) =>
        [.. inputs.Select(input => JsonName(input.Input))];

    private static string JsonName(RuleInput input)
    {
        string name = input.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
