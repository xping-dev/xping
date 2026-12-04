// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Rules;
using Xping.Core.Rules;

namespace Xping.Cli.Tests.Rules;

public sealed class CheckRulesTests
{
    [Fact]
    public void TheRuleListMatchesTheCatalog()
    {
        string[] ids = [.. CheckRules.All.Select(rule => rule.Descriptor.Id)];

        Assert.Equal(ids.Order(StringComparer.Ordinal).Distinct(StringComparer.Ordinal), ids);
        Assert.All(CheckRules.All, rule => Assert.Same(RuleCatalog.Find(rule.Descriptor.Id), rule.Descriptor));
    }
}
