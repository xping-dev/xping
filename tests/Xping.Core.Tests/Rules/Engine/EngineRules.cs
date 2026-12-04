// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Time.Testing;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Rules.Engine;

/// <summary>Test-only rules for the engine (Spec 018 §7), next to Spec 004 §10's.</summary>
internal static class EngineRules
{
    /// <summary>Throws its exception, always or only when it sees history.</summary>
    public sealed class ThrowingRule(string id, Func<Exception> exception, bool onlyWithHistory = false, params RuleInputRequirement[] inputs) : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor(
            id, inputs.Length > 0 ? inputs : [Required(RuleInput.TestChanges), Optional(RuleInput.Baselines)]);

        public int Calls { get; private set; }

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            Calls++;
            if (!onlyWithHistory || context.Baselines is not null)
                throw exception();

            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            return [.. changes.Where(c => c.Kind != TestChangeKind.Unchanged).Select(c => TestRules.ForChange(id, c, changes))];
        }
    }

    /// <summary>Returns malformed findings when it sees history, well-formed ones without.</summary>
    public sealed class MalformedWithHistoryRule : IRule
    {
        public RuleDescriptor Descriptor { get; } =
            RuleSamples.Descriptor("XP921", Required(RuleInput.TestChanges), Optional(RuleInput.Baselines));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            IReadOnlyList<TestChange> changes = context.TestChanges ?? [];
            return
            [
                .. changes.Where(c => c.Kind != TestChangeKind.Unchanged).Select(c => TestRules.ForChange(
                    Descriptor.Id,
                    c,
                    changes,
                    confidence: context.Baselines is null ? DetectionConfidence.High : DetectionConfidence.Medium)),
            ];
        }
    }

    /// <summary>Cancels the run's source, then throws as a rule observing the token would.</summary>
    public sealed class CancellingRule(CancellationTokenSource source) : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP922", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            source.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }
    }

    /// <summary>Counts its calls, moves the clock, and returns nothing.</summary>
    public sealed class CountingRule(string id, FakeTimeProvider? time = null, TimeSpan step = default, params RuleInputRequirement[] inputs) : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor(id, inputs.Length > 0 ? inputs : [Required(RuleInput.TestChanges)]);

        public int Calls { get; private set; }

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            Calls++;
            time?.Advance(step);
            return [];
        }
    }

    /// <summary>Returns null instead of a list.</summary>
    public sealed class NullListRule : IRule
    {
        public RuleDescriptor Descriptor { get; } = RuleSamples.Descriptor("XP923", Required(RuleInput.TestChanges));

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken) => null!;
    }

    /// <summary>Returns the findings it was given, whatever the inputs.</summary>
    public sealed class FixedRule(RuleDescriptor descriptor, params Finding[] findings) : IRule
    {
        public RuleDescriptor Descriptor { get; } = descriptor;

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken) => findings;
    }

    /// <summary>A level-locked rule, like XP005, returning nothing.</summary>
    public sealed class LockedRule : IRule
    {
        public RuleDescriptor Descriptor { get; } =
            new("XP924", "locked-rule", RuleCategory.Triage, "Locked rule", PolicyLevel.Info, LevelLocked: true, [Required(RuleInput.TestChanges)],
                "A locked rule for tests.", InlineSuppressible: false, SuppressionTargetKind.Test);

        public int Calls { get; private set; }

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
        {
            Calls++;
            return [];
        }
    }
}
