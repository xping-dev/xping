// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.ExpectationChanged;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;

namespace Xping.Core.Tests.Rules.ExpectationChanged;

/// <summary>XP009's cases (Spec 085 §9.2): Spec 028's facts builder, plus snapshot files.</summary>
internal static class Xp009
{
    public static ExpectationChangedRule Rule { get; } = new();

    /// <summary>Evaluates XP009, with Spec 004 §8's three harness checks on the same inputs.</summary>
    public static IReadOnlyList<Finding> Run(IReadOnlyList<TestChange> changes, params ChangedFile[] files)
    {
        RuleInputs inputs = new(TestChanges: changes, ChangedFiles: files);
        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
        return RuleHarness.Evaluate(Rule, inputs);
    }

    public static IReadOnlyList<Finding> Run(AssertionFact[] old, AssertionFact[] @new) => Run(Xp001.Modified(old, @new));

    /// <summary>The findings of snapshot files alone.</summary>
    public static IReadOnlyList<Finding> Run(params ChangedFile[] files) => Run([], files);

    /// <summary>The single finding.</summary>
    public static Finding One(AssertionFact[] old, AssertionFact[] @new) => Assert.Single(Run(old, @new));

    /// <summary><c>Assert.Equal(name, root)</c>, the name holding <paramref name="resolved"/>.</summary>
    public static AssertionFact Named(int line, string root, string name, string? resolved = null) =>
        Xp001.A(line, root, expected: name, literal: false, resolved: resolved, text: $"Assert.Equal({name}, {root})");

    /// <summary>A verified call with an exact count.</summary>
    public static AssertionFact Times(int line, int count, string root = "gateway.Send") =>
        Xp001.A(line, root, AssertionLevel.Exact, "moq:Verify", SubjectAspect.Calls, parameters: [Xp001.P(ParameterRole.ExactCount, count)]);

    /// <summary>A modified snapshot file.</summary>
    public static ChangedFile Snapshot(string path, string? old = null, string? @new = null) =>
        Snapshot(path, FileChangeStatus.Modified, old: old, @new: @new);

    public static ChangedFile Snapshot(string path, FileChangeStatus status, string? oldPath = null, string? old = null, string? @new = null, bool sameContent = false) =>
        new(new SourceFilePair(path, oldPath, status, "other", old, @new, SameContent: sameContent), FileRole.Snapshot);
}
