// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Analysis;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules;

namespace Xping.Cli.Tests.Analysis;

/// <summary>Rules and policy over a diff (Spec 027 §5.4 steps 4–6, §9).</summary>
public sealed class CheckEvaluationTests
{
    private static readonly ConfigSides Defaults = ConfigSides.Single(XpingConfig.Default);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static RuleDescriptor Descriptor(string id, params RuleInputRequirement[] inputs) =>
        new(id, "test-rule", RuleCategory.Weakening, "Test rule", PolicyLevel.Warn, LevelLocked: false, inputs,
            "A rule for tests.", InlineSuppressible: true, SuppressionTargetKind.Test);

    [Fact]
    public void BothOrNeitherOfDiffAndSidesIsAnArgumentException() =>
        Assert.Throws<ArgumentException>(() => CheckEvaluation.Evaluate(
            diff: null, sides: null, null, null, null, AuthorshipVerdict.Unknown, TimeProvider.System, Token));

    [Fact]
    public void WithoutADiffThereIsNoBaseAndOnlyRulesAndPolicyAreTimed()
    {
        Evaluation evaluation = CheckEvaluation.Evaluate(
            diff: null, Defaults, null, null, null, AuthorshipVerdict.Unknown, TimeProvider.System, Token);

        Assert.Equal(["rules", "policy"], evaluation.Stages.Select(stage => stage.Name));
        Assert.Empty(evaluation.Policy.Findings);
        Assert.Equal(new PolicySummary(Authorship.Unknown, AppliedPolicy.Base, []), evaluation.Policy.Summary);
    }

    [Fact]
    public void ARuleWithoutItsInputIsSkippedAndOneThatThrowsIsContained()
    {
        IRule[] rules =
        [
            new FakeRule(Descriptor("XP901", new RuleInputRequirement(RuleInput.Results, Required: true))),
            new FakeRule(Descriptor("XP902"), new InvalidOperationException("boom")),
        ];

        Evaluation evaluation = CheckEvaluation.Evaluate(
            rules, diff: null, Defaults, null, null, null, AuthorshipVerdict.Unknown, TimeProvider.System, Token);

        Assert.Equal([DiagnosticCodes.RuleSkipped, DiagnosticCodes.RuleFailed], evaluation.Diagnostics.Select(d => d.Code));
        Assert.Equal([RuleRunState.Skipped, RuleRunState.Failed], evaluation.Runs.Select(run => run.State));
    }

    [Fact]
    public void TheAgentOverlayAppliesForAnAgentVerdict()
    {
        XpingConfig config = XpingConfig.Default with
        {
            Policy = XpingConfig.Default.Policy with { Agents = PolicyLayer.Empty },
        };
        AuthorshipVerdict agent = new(Authorship.Agent, [new PolicySignal("agentFlag", "Marked as agent-authored by the caller.")]);

        Evaluation evaluation = CheckEvaluation.Evaluate(
            diff: null, ConfigSides.Single(config), null, null, null, agent, TimeProvider.System, Token);

        Assert.Equal(AppliedPolicy.Agent, evaluation.Policy.Summary.Applied);
    }

    private sealed class FakeRule(RuleDescriptor descriptor, Exception? failure = null) : IRule
    {
        public RuleDescriptor Descriptor => descriptor;

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken) =>
            failure is null ? [] : throw failure;
    }
}
