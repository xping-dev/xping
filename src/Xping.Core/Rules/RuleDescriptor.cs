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
/// <param name="Summary">
/// What the rule reports, in one or two plain sentences: no Markdown, no line breaks, at most 200
/// characters, ending with a period (Spec 046 §3.1).
/// </param>
/// <param name="InlineSuppressible">
/// Whether an <c>xping:ignore</c> comment can reach the rule's findings. False when they aren't tied
/// to a test's source.
/// </param>
/// <param name="SuggestedSuppressionKey">
/// The <c>.xping.yml</c> suppression key docs and messages suggest. Advice only: it doesn't change
/// what a suppression matches.
/// </param>
public sealed record RuleDescriptor(
    string Id,
    string Slug,
    RuleCategory Category,
    string Title,
    PolicyLevel DefaultLevel,
    bool LevelLocked,
    IReadOnlyList<RuleInputRequirement> Inputs,
    string Summary,
    bool InlineSuppressible,
    SuppressionTargetKind SuggestedSuppressionKey);
