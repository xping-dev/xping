// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules;

namespace Xping.Core.Tests.Rules;

// Spec 046 §3.1–§3.3: the docs fields of each descriptor.
public sealed class RuleMetadataTests
{
    [Fact]
    public void EverySummaryIsPlainAndShort() =>
        Assert.All(RuleCatalog.All, rule =>
        {
            Assert.InRange(rule.Summary.Length, 1, 200);
            Assert.EndsWith(".", rule.Summary, StringComparison.Ordinal);
            Assert.True(char.IsUpper(rule.Summary[0]), rule.Summary);
            Assert.Equal(-1, rule.Summary.IndexOfAny(['`', '*', '[', '<', '#', '\n', '\r']));
            Assert.Equal(rule.Summary.Trim(), rule.Summary);
        });

    [Fact]
    public void TheHelpUriIsTheLowercaseIdPage()
    {
        Assert.Equal("https://docs.xping.io/reference/rules/", RuleCatalog.DocsBaseUrl);
        Assert.All(RuleCatalog.All, rule => Assert.Equal(
            RuleCatalog.DocsBaseUrl + "xp" + rule.Id[2..] + ".html",
            RuleCatalog.HelpUri(rule).AbsoluteUri));
        Assert.Equal(
            new Uri("https://docs.xping.io/reference/rules/xp001.html"),
            RuleCatalog.HelpUri(RuleCatalog.All[0]));
    }

    [Fact]
    public void OnlyXP005AndXP010AreNotInlineSuppressible() =>
        Assert.Equal(
            [RuleIds.FailureTriage, RuleIds.PipelineWeakened],
            RuleCatalog.All.Where(rule => !rule.InlineSuppressible).Select(rule => rule.Id));

    [Fact]
    public void OnlyXP010SuggestsAPath() =>
        Assert.Equal(
            [RuleIds.PipelineWeakened],
            RuleCatalog.All.Where(rule => rule.SuggestedSuppressionKey == SuppressionTargetKind.Path).Select(rule => rule.Id));
}
