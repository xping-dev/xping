// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Rules;

/// <summary>Small builders for rule-contract tests: facts, versions and changes by hand.</summary>
internal static class RuleSamples
{
    public static TestFacts Test(string name, string? fingerprint = null, int line = 10, IReadOnlyList<string>? concreteClasses = null) =>
        new()
        {
            Name = name,
            Fingerprint = fingerprint,
            ConcreteClasses = concreteClasses ?? [],
            Span = new Span { Line = line, Column = 5, EndLine = line + 5, EndColumn = 6 },
        };

    public static FileFacts File(
        string path,
        FileChangeStatus status = FileChangeStatus.Modified,
        IReadOnlyList<TestFacts>? old = null,
        IReadOnlyList<TestFacts>? @new = null,
        string? oldPath = null) =>
        new()
        {
            Path = path,
            OldPath = oldPath,
            Status = status,
            Language = "csharp",
            Old = status == FileChangeStatus.Added ? null : new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = old ?? [] },
            New = status == FileChangeStatus.Deleted ? null : new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = @new ?? [] },
        };

    public static TestVersion Head(FileFacts file, TestFacts test) => new(file, LocationSide.Head, test);

    public static TestVersion Base(FileFacts file, TestFacts test) => new(file, LocationSide.Base, test);

    public static TestChange Added(FileFacts file, TestFacts test) => new(TestChangeKind.Added, null, Head(file, test));

    public static TestChange Deleted(FileFacts file, TestFacts test) => new(TestChangeKind.Deleted, Base(file, test), null);

    public static TestChange Paired(TestChangeKind kind, FileFacts file, TestFacts old, TestFacts @new) =>
        new(kind, Base(file, old), Head(file, @new), TestPairing.Name);

    public static RuleDescriptor Descriptor(string id, params RuleInputRequirement[] inputs) =>
        new(id, "test-rule", RuleCategory.Weakening, "Test rule", PolicyLevel.Warn, LevelLocked: false, inputs,
            "A rule for tests.", InlineSuppressible: true, SuppressionTargetKind.Test);

    public static RuleInputRequirement Required(RuleInput input) => new(input, Required: true);

    public static RuleInputRequirement Optional(RuleInput input) => new(input, Required: false);

    /// <summary>
    /// Pairs the tests of each file by name, as a stand-in for Spec 017's matcher: both sides →
    /// modified (unchanged when the body hash, skip and disabled state are the same), one side →
    /// added or deleted.
    /// </summary>
    public static IReadOnlyList<TestChange> PairByName(ChangeSetFacts facts)
    {
        List<TestChange> changes = [];
        foreach (FileFacts file in facts.Files)
        {
            IReadOnlyList<TestFacts> oldTests = file.Old?.Tests ?? [];
            IReadOnlyList<TestFacts> newTests = file.New?.Tests ?? [];
            foreach (TestFacts old in oldTests)
            {
                TestFacts? match = newTests.FirstOrDefault(t => string.Equals(t.Name, old.Name, StringComparison.Ordinal));
                if (match is null)
                {
                    changes.Add(Deleted(file, old));
                    continue;
                }

                bool same = string.Equals(old.Body?.Hash, match.Body?.Hash, StringComparison.Ordinal)
                    && (old.Skip is null) == (match.Skip is null)
                    && (old.Disabled is null) == (match.Disabled is null);
                changes.Add(Paired(same ? TestChangeKind.Unchanged : TestChangeKind.Modified, file, old, match));
            }

            foreach (TestFacts added in newTests.Where(t => !oldTests.Any(o => string.Equals(o.Name, t.Name, StringComparison.Ordinal))))
                changes.Add(Added(file, added));
        }

        return changes;
    }
}
