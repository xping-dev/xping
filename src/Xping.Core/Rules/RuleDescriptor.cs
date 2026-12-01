// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>What a rule is (Spec 004 §3.2). <see cref="RuleCatalog"/> holds one per rule ID.</summary>
/// <param name="Id">The rule ID, <c>XP</c> and three digits; the only key in config and suppressions.</param>
/// <param name="Slug">Lowercase kebab-case, for output and docs only.</param>
/// <param name="Category">What the rule looks for.</param>
/// <param name="Title">Sentence case, no final period, at most 60 characters.</param>
/// <param name="DefaultLevel">The level when config says nothing.</param>
/// <param name="LevelLocked">Whether config may not set the level.</param>
/// <param name="Inputs">The inputs the rule reads.</param>
public sealed record RuleDescriptor(
    string Id,
    string Slug,
    RuleCategory Category,
    string Title,
    PolicyLevel DefaultLevel,
    bool LevelLocked,
    IReadOnlyList<RuleInputRequirement> Inputs);
