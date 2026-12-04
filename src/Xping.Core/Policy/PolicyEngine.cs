// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Frozen;
using System.Globalization;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Policy;

/// <summary>
/// Turns the engine's findings into what the check reports (Spec 019): resolves each finding's level
/// from both config sides and the agent overlay, drops the ones at <c>off</c>, and applies inline
/// and config suppressions. Pure: no IO, no clock, no environment.
/// </summary>
public static class PolicyEngine
{
    /// <summary>
    /// The rules an <c>xping:ignore</c> comment can't reach (§6.1): those whose findings aren't tied
    /// to a test's source (XP005, XP010). From <see cref="RuleDescriptor.InlineSuppressible"/>.
    /// </summary>
    public static IReadOnlySet<string> InlineUnreachableRuleIds { get; } = RuleCatalog.All
        .Where(rule => !rule.InlineSuppressible)
        .Select(rule => rule.Id)
        .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The rules that are off for every finding they could make, so the engine doesn't run them
    /// (§5, Spec 018 §3.2). Safe, not exact: a rule in the set always resolves to <c>off</c>, but a
    /// rule off everywhere through a hidden override may be left out.
    /// </summary>
    /// <param name="sides">The run's config sides.</param>
    /// <returns>Catalog rule IDs, compared ordinally.</returns>
    public static IReadOnlySet<string> OffRuleIds(ConfigSides sides)
    {
        ArgumentNullException.ThrowIfNull(sides);
        IReadOnlyList<XpingConfig> policySides = sides.PolicySides;
        return RuleCatalog.All
            .Where(rule => !rule.LevelLocked && policySides.All(side => IsOffOn(side, rule)))
            .Select(rule => rule.Id)
            .ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Resolves the engine's findings (§4–§7): the stricter level of the policy sides, capped by
    /// each finding's ceiling. Findings at <c>off</c> are dropped; the rest get the first inline or
    /// config suppression that matches, and ignored inline comments give XPD032.
    /// </summary>
    /// <param name="findings">The engine's findings, before policy.</param>
    /// <param name="sides">The run's config sides.</param>
    /// <param name="hasDiffBase">False when the run has no base: no suppression is marked as added in the change.</param>
    /// <param name="testChanges">The engine's test changes; null when there are no facts.</param>
    /// <param name="authorship">Who wrote the change (Spec 050).</param>
    /// <returns>The findings in <see cref="FindingOrder"/>, the policy summary and diagnostics.</returns>
    /// <exception cref="ArgumentException">A finding's rule isn't in the catalog, or a finding is null.</exception>
    public static PolicyResult Resolve(
        IReadOnlyList<Finding> findings,
        ConfigSides sides,
        bool hasDiffBase,
        IReadOnlyList<TestChange>? testChanges,
        AuthorshipVerdict authorship)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(authorship);

        bool agentRun = authorship.Authorship == Authorship.Agent;
        IReadOnlyList<XpingConfig> policySides = sides.PolicySides;
        var context = new SuppressionContext(sides.Suppressions, hasDiffBase, testChanges ?? []);
        var resolved = new List<ResolvedFinding>(findings.Count);
        foreach (Finding finding in findings)
        {
            if (finding is null)
                throw new ArgumentException("A finding is null.", nameof(findings));
            RuleDescriptor rule = RuleCatalog.Find(finding.RuleId)
                ?? throw new ArgumentException($"Rule {finding.RuleId} isn't in the catalog.", nameof(findings));

            // History, message, evidence and confidence never reach the level (§4.3).
            string? policyPath = finding.PrimaryLocation?.PolicyPath;
            PolicyLevel level = policySides.Max(side => LevelOn(side, rule, policyPath, agentRun));
            level = PolicyLevels.ApplyCeiling(level, finding.Ceiling);
            if (level != PolicyLevel.Off)
                resolved.Add(new ResolvedFinding(finding, level, context.Find(finding, rule)));
        }

        resolved.Sort((left, right) => FindingOrder.Compare(left.Finding, right.Finding));
        IReadOnlyList<Diagnostic> diagnostics = context.Ignored(resolved);

        AppliedPolicy applied = agentRun && policySides.Any(side => side.Policy.Agents is not null)
            ? AppliedPolicy.Agent
            : AppliedPolicy.Base;
        var summary = new PolicySummary(authorship.Authorship, applied, authorship.Signals);
        return new PolicyResult(resolved, summary, diagnostics);
    }

    /// <summary>The level of one rule on one side for one policy path (§4.1, Spec 005 §6.1).</summary>
    /// <param name="side">One policy side.</param>
    /// <param name="rule">The rule.</param>
    /// <param name="policyPath">The finding's policy path; null when it has no location.</param>
    /// <param name="agentRun">Whether the agent overlay applies.</param>
    /// <returns><see cref="Decide"/>'s level.</returns>
    public static PolicyLevel LevelOn(XpingConfig side, RuleDescriptor rule, string? policyPath, bool agentRun) =>
        Decide(side, rule, policyPath, agentRun).Level;

    /// <summary>
    /// The level of one rule on one side for one policy path, with the config entry that set it
    /// (§4.1).
    /// </summary>
    /// <param name="side">One policy side.</param>
    /// <param name="rule">The rule.</param>
    /// <param name="policyPath">The finding's policy path; null when it has no location.</param>
    /// <param name="agentRun">Whether the agent overlay applies.</param>
    /// <returns>The level and its entry path; the path is null for the catalog default and a locked rule.</returns>
    public static PolicyDecision Decide(XpingConfig side, RuleDescriptor rule, string? policyPath, bool agentRun)
    {
        ArgumentNullException.ThrowIfNull(side);
        ArgumentNullException.ThrowIfNull(rule);
        int? overrideIndex = null;
        if (policyPath is not null)
        {
            for (int i = side.Overrides.Count - 1; i >= 0; i--)
            {
                if (side.Overrides[i].Paths.Any(pattern => pattern.IsMatch(policyPath)))
                {
                    overrideIndex = i;
                    break;
                }
            }
        }

        return Walk(side, rule, overrideIndex, agentRun);
    }

    // §4.1's steps with a given override, or none. Decide picks the last matching one; OffRuleIds
    // walks every one, so both share these steps (§13).
    private static PolicyDecision Walk(XpingConfig side, RuleDescriptor rule, int? overrideIndex, bool agentRun)
    {
        // Q20: no key reaches a locked rule.
        if (rule.LevelLocked)
            return new PolicyDecision(rule.DefaultLevel, null);

        var decision = new PolicyDecision(rule.DefaultLevel, null);
        decision = Apply(decision, side.Policy.Base, rule, "policy");
        if (overrideIndex is int i)
        {
            string prefix = string.Create(CultureInfo.InvariantCulture, $"overrides[{i}].policy");
            decision = Apply(decision, side.Overrides[i].Policy, rule, prefix);
        }

        // The overlay only raises, even for a config built in code that skipped Spec 005 §8's check;
        // a tie keeps the base entry.
        if (agentRun && Overlay(side, rule) is { } overlay && overlay.Level > decision.Level)
            decision = overlay;
        return decision;
    }

    private static PolicyDecision Apply(PolicyDecision decision, PolicyLayer layer, RuleDescriptor rule, string prefix)
    {
        if (layer.Default is PolicyLevel level)
            decision = new PolicyDecision(level, prefix + ".default");
        if (layer.Categories.TryGetValue(rule.Category, out level))
            decision = new PolicyDecision(level, $"{prefix}.categories.{ConfigValues.Name(rule.Category)}");
        if (layer.Rules.TryGetValue(rule.Id, out level))
            decision = new PolicyDecision(level, $"{prefix}.rules.{rule.Id}");
        return decision;
    }

    // agents.rules[r] ?? agents.categories[c] ?? agents.default; null when none is set.
    private static PolicyDecision? Overlay(XpingConfig side, RuleDescriptor rule)
    {
        PolicyLayer? agents = side.Policy.Agents;
        if (agents is null)
            return null;
        if (agents.Rules.TryGetValue(rule.Id, out PolicyLevel level))
            return new PolicyDecision(level, $"policy.agents.rules.{rule.Id}");
        if (agents.Categories.TryGetValue(rule.Category, out level))
            return new PolicyDecision(level, $"policy.agents.categories.{ConfigValues.Name(rule.Category)}");
        return agents.Default is PolicyLevel fallback ? new PolicyDecision(fallback, "policy.agents.default") : null;
    }

    // §5: off at the root, under every override (hidden or not), and in the overlay entry, read
    // whatever the authorship so the set doesn't depend on it.
    private static bool IsOffOn(XpingConfig side, RuleDescriptor rule)
    {
        if (Walk(side, rule, overrideIndex: null, agentRun: false).Level != PolicyLevel.Off)
            return false;
        for (int i = 0; i < side.Overrides.Count; i++)
        {
            if (Walk(side, rule, i, agentRun: false).Level != PolicyLevel.Off)
                return false;
        }

        return Overlay(side, rule) is not { } overlay || overlay.Level == PolicyLevel.Off;
    }
}
