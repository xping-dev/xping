// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules;

namespace Xping.Core.Config;

/// <summary>The config file's spelling of levels and categories (Spec 005 §2).</summary>
internal static class ConfigValues
{
    internal static PolicyLevel? Level(string? text) => text switch
    {
        "off" => PolicyLevel.Off,
        "info" => PolicyLevel.Info,
        "warn" => PolicyLevel.Warn,
        "block" => PolicyLevel.Block,
        _ => null,
    };

    internal static RuleCategory? Category(string? text) => text switch
    {
        "weakening" => RuleCategory.Weakening,
        "triage" => RuleCategory.Triage,
        "fingerprint" => RuleCategory.Fingerprint,
        "review" => RuleCategory.Review,
        "pipeline" => RuleCategory.Pipeline,
        _ => null,
    };

    internal static string Name(PolicyLevel level) => level switch
    {
        PolicyLevel.Off => "off",
        PolicyLevel.Info => "info",
        PolicyLevel.Warn => "warn",
        PolicyLevel.Block => "block",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown level."),
    };

    internal static string Name(RuleCategory category) => category switch
    {
        RuleCategory.Weakening => "weakening",
        RuleCategory.Triage => "triage",
        RuleCategory.Fingerprint => "fingerprint",
        RuleCategory.Review => "review",
        RuleCategory.Pipeline => "pipeline",
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown category."),
    };
}
