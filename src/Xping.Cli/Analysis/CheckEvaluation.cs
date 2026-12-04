// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Rules;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

namespace Xping.Cli.Analysis;

/// <summary>
/// Rules and policy over a diff (Spec 027 §5.4 steps 4–6). The only reference to
/// <see cref="CheckRules.All"/> (Spec 018 §4), so <c>check</c> and <c>analyze</c> can't run different lists.
/// </summary>
internal static class CheckEvaluation
{
    /// <summary>Runs <see cref="CheckRules.All"/> and resolves policy.</summary>
    /// <param name="diff">The diff; null for a check without a diff base (a push or scheduled run).</param>
    /// <param name="sides">Null when <paramref name="diff"/> is set (its sides are used); required otherwise.</param>
    /// <param name="results">The assembled run (Spec 023); null in <c>analyze</c>.</param>
    /// <param name="baselines">History baselines; null in <c>analyze</c>.</param>
    /// <param name="fingerprints">The fingerprint search (Spec 033); null without a diff, so XP006 and XP007 skip (XPD029).</param>
    /// <param name="authorship">Who wrote the change (Spec 050, or the caller's <c>--agent</c>).</param>
    /// <param name="time">Measures the stages and the rules.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>Findings after policy, diagnostics, stages and rule runs.</returns>
    /// <exception cref="ArgumentException">Both or neither of <paramref name="diff"/> and <paramref name="sides"/>.</exception>
    public static Evaluation Evaluate(
        DiffAnalysis? diff,
        ConfigSides? sides,
        TestRun? results,
        IBaselineSource? baselines,
        IFingerprintSearch? fingerprints,
        AuthorshipVerdict authorship,
        TimeProvider time,
        CancellationToken cancellationToken) =>
        Evaluate(CheckRules.All, diff, sides, results, baselines, fingerprints, authorship, time, cancellationToken);

    /// <summary>The same with another rule list: tests only.</summary>
    internal static Evaluation Evaluate(
        IReadOnlyList<IRule> rules,
        DiffAnalysis? diff,
        ConfigSides? sides,
        TestRun? results,
        IBaselineSource? baselines,
        IFingerprintSearch? fingerprints,
        AuthorshipVerdict authorship,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(authorship);
        ArgumentNullException.ThrowIfNull(time);
        if ((diff is null) == (sides is null))
            throw new ArgumentException("Pass the diff or the config sides, not both and not neither.", nameof(sides));

        // Both sides with a diff (Spec 018 §3.2); one file without.
        ConfigSides applied = diff?.Sides ?? sides!;
        RuleInputs inputs = new(
            TestChanges: diff?.TestChanges,
            ChangedFiles: diff?.Changes.Files,
            Results: results,
            Baselines: baselines,
            PullRequestText: diff?.PullRequestText,
            FingerprintSearch: fingerprints);

        long rulesStarted = time.GetTimestamp();
        RuleEngineResult engine = RuleEngine.Run(rules, inputs, PolicyEngine.OffRuleIds(applied), time, cancellationToken);
        StageTiming rulesStage = new("rules", (long)time.GetElapsedTime(rulesStarted).TotalMilliseconds);

        long policyStarted = time.GetTimestamp();
        PolicyResult policy = PolicyEngine.Resolve(engine.Findings, applied, hasDiffBase: diff is not null, diff?.TestChanges, authorship);
        StageTiming policyStage = new("policy", (long)time.GetElapsedTime(policyStarted).TotalMilliseconds);

        return new Evaluation(
            policy,
            [.. diff?.Diagnostics ?? [], .. engine.Diagnostics, .. policy.Diagnostics],
            [.. diff?.Stages ?? [], rulesStage, policyStage],
            engine.Runs);
    }
}

/// <summary>What <see cref="CheckEvaluation.Evaluate(DiffAnalysis?, ConfigSides?, TestRun?, IBaselineSource?, IFingerprintSearch?, AuthorshipVerdict, TimeProvider, CancellationToken)"/> returns (Spec 027 §9).</summary>
/// <param name="Policy">Spec 019's resolved findings and summary.</param>
/// <param name="Diagnostics">The diff's, then the engine's (XPD029, XPD030), then policy's.</param>
/// <param name="Stages">The diff's stages, then <c>rules</c>, <c>policy</c>.</param>
/// <param name="Runs">One per rule (Spec 018 §3.7), for the verbose log.</param>
internal sealed record Evaluation(
    PolicyResult Policy,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<StageTiming> Stages,
    IReadOnlyList<RuleRun> Runs);
