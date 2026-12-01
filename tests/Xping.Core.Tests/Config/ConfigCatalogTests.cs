// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Rules;
using static Xping.Core.Tests.Config.ConfigTestHelpers;

namespace Xping.Core.Tests.Config;

public sealed class ConfigCatalogTests
{
    private const string Version = "schemaVersion: \"1.0\"\n";

    [Theory]
    [InlineData("policy:\n  rules:\n    XP005: block\n", 4, 5, "XP005 can't be configured")]
    [InlineData("policy:\n  categories:\n    triage: warn\n", 4, 5, "category 'triage' can't be configured")]
    [InlineData("policy:\n  agents:\n    rules:\n      XP005: block\n", 5, 7, "XP005 can't be configured")]
    [InlineData("policy:\n  agents:\n    categories:\n      triage: block\n", 5, 7, "category 'triage' can't be configured")]
    [InlineData("overrides:\n  - paths: [\"a/**\"]\n    policy:\n      rules:\n        XP005: off\n", 6, 9, "XP005 can't be configured")]
    [InlineData("overrides:\n  - paths: [\"a/**\"]\n    policy:\n      categories:\n        triage: off\n", 6, 9, "category 'triage' can't be configured")]
    public void ALockedRuleCannotBeNamedAnywhere(string body, int line, int column, string message)
    {
        Diagnostic error = SingleError(Version + body);

        Assert.Equal(DiagnosticCodes.ConfigInvalid, error.Code);
        Assert.Equal((line, column), (error.Line, error.Column));
        Assert.StartsWith(message, error.Message, StringComparison.Ordinal);
        Assert.Contains("fixed at info (failure triage never gates)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultDoesNotNameALockedRule()
    {
        Valid(Version + "policy:\n  default: block\n  agents:\n    default: block\n"
            + "overrides:\n  - paths: [\"a/**\"]\n    policy:\n      default: off\n");
    }

    [Fact]
    public void SuppressingALockedRuleIsAllowed()
    {
        Valid(Version + "suppressions:\n  - rules: [XP005]\n    test: A.B\n    reason: known\n");
    }

    [Theory]
    [InlineData("policy:\n  rules:\n    XP001: warn\n  agents:\n    rules:\n      XP001: info\n",
        "agents.rules.XP001 'info' is lower than XP001's root level ('warn', policy.rules.XP001)")]
    [InlineData("policy:\n  agents:\n    default: info\n",
        "agents.default 'info' is lower than XP001's root default ('warn', its catalog default); the agent policy can only raise levels")]
    [InlineData("policy:\n  default: warn\n  agents:\n    categories:\n      weakening: info\n",
        "agents.categories.weakening 'info' is lower than XP001's root category level ('warn', policy.default)")]
    public void AnOverlayEntryBelowTheRootIsAnError(string body, string message)
    {
        Diagnostic error = SingleError(Version + body);

        Assert.StartsWith(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOverlayErrorIsAtTheEntry()
    {
        Diagnostic error = SingleError(Version + "policy:\n  agents:\n    default: info\n");

        Assert.Equal((4, 5), (error.Line, error.Column));
    }

    [Fact]
    public void ABroadOverlayEntryIsNotHeldAgainstANarrowRootEntry()
    {
        XpingConfig config = Valid(Version + "policy:\n  rules:\n    XP001: block\n  agents:\n    default: warn\n");

        Assert.Equal(PolicyLevel.Warn, config.Policy.Agents!.Default);
    }

    [Fact]
    public void AnOverlayEntryIsComparedOnlyWithTheRulesItDecides()
    {
        // agents.default doesn't decide XP001 here (agents.rules does), and every other rule's
        // catalog default is at most warn.
        Valid(Version + "policy:\n  rules:\n    XP001: block\n  agents:\n    default: warn\n    rules:\n      XP001: block\n");

        // XP001 is decided by its own entry, so the default is first held against XP002.
        Diagnostic error = SingleError(Version + "policy:\n  agents:\n    default: info\n    rules:\n      XP001: warn\n");
        Assert.StartsWith("agents.default 'info' is lower than XP002's", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OverridesAreNotPartOfTheOverlayCheck()
    {
        Valid(Version + "policy:\n  agents:\n    default: warn\n"
            + "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      default: block\n");
        Valid(Version + "policy:\n  default: info\n  agents:\n    default: info\n"
            + "overrides:\n  - paths: [\"legacy/**\"]\n    policy:\n      default: block\n");
    }
}
