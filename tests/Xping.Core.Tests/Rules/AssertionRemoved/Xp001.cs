// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.AssertionRemoved;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Rules.AssertionRemoved;

/// <summary>
/// A small facts builder for XP001's unit cases (Spec 028 §11.2), so each test reads as its case:
/// assertions with matcher, level, root, aspect, parameters and site; helper calls; timeouts.
/// </summary>
internal static class Xp001
{
    public const string Path = "tests/Acme.Tests/FeeTests.cs";

    public static AssertionRemovedRule Rule { get; } = new();

    /// <summary>An assertion; its text is built from the matcher, expected value and root unless given.</summary>
    public static AssertionFact A(
        int line,
        string? root,
        AssertionLevel? level = AssertionLevel.Exact,
        string? matcher = "xunit:Assert.Equal",
        SubjectAspect? aspect = SubjectAspect.Value,
        string? expected = null,
        bool literal = true,
        NumericParameter[]? parameters = null,
        bool swallowed = false,
        bool inLoop = false,
        string? viaHelper = null,
        string? text = null,
        string? resolved = null) =>
        new()
        {
            Matcher = matcher,
            Level = level,
            Subject = root is null ? null : new AssertionSubject { Root = root, Aspect = aspect },
            Expected = expected is null ? null : new ExpectedValue { Fingerprint = expected, Literal = literal, Resolved = resolved },
            Parameters = parameters ?? [],
            Site = swallowed || inLoop || viaHelper is not null
                ? new AssertionSite { Swallowed = swallowed, InLoop = inLoop, ViaHelper = viaHelper }
                : null,
            Span = new Span { Line = line, Column = 9, EndLine = line, EndColumn = 40 },
            Text = text ?? $"{matcher?.Split(':')[^1] ?? "Check"}({(expected is null ? string.Empty : expected + ", ")}{root})",
        };

    /// <summary><c>Assert.Equal(expected, root)</c>, exact on the value.</summary>
    public static AssertionFact Equal(int line, string root, string expected = "42", SubjectAspect aspect = SubjectAspect.Value) =>
        A(line, root, AssertionLevel.Exact, "xunit:Assert.Equal", aspect, expected, text: $"Assert.Equal({expected}, {root})");

    /// <summary><c>Assert.True(root &gt; bound)</c>, a bounded lower bound.</summary>
    public static AssertionFact Above(int line, string root, double bound = 0) =>
        A(line, root, AssertionLevel.Bounded, "xunit:Assert.True", parameters: [P(ParameterRole.LowerBound, bound)], text: $"Assert.True({root} > {bound})");

    /// <summary><c>Assert.NotNull(root)</c>, a shape check.</summary>
    public static AssertionFact NotNull(int line, string root) =>
        A(line, root, AssertionLevel.Shape, "xunit:Assert.NotNull", text: $"Assert.NotNull({root})");

    /// <summary>An assertion no table row recognizes: no matcher, no level, no root.</summary>
    public static AssertionFact Unrecognized(int line, string text = "result.Should().BeSomethingNew(42)") =>
        A(line, null, level: null, matcher: null, aspect: null, text: text);

    public static NumericParameter P(ParameterRole role, double value) => new() { Role = role, Value = value };

    public static HelperCall Helper(string name, int line) =>
        new() { Name = name, Span = new Span { Line = line, Column = 9, EndLine = line, EndColumn = 30 } };

    public static TimeoutFact Elapsed(AssertionFact assertion, string subject, TimeoutValueKind kind = TimeoutValueKind.Declared, double? ms = 500) =>
        new()
        {
            Source = "elapsedAssertion",
            Value = new TimeoutValue { Kind = kind, Ms = kind == TimeoutValueKind.Declared ? ms : null },
            Subject = subject,
            Span = assertion.Span,
            Text = assertion.Text,
        };

    /// <summary>A test with the given assertions.</summary>
    public static TestFacts Test(string name, int line, params AssertionFact[] assertions) =>
        new()
        {
            Name = "Acme.Tests.FeeTests." + name,
            Framework = "xunit",
            Span = new Span { Line = line, Column = 5, EndLine = line + 30, EndColumn = 6 },
            Assertions = assertions,
        };

    /// <summary>One modified test: the same name on both sides of one file.</summary>
    public static IReadOnlyList<TestChange> Modified(TestFacts old, TestFacts @new, ClassUnderTestChange? classUnderTest = null)
    {
        FileFacts file = RuleSamples.File(Path, old: [old], @new: [@new]);
        return [RuleSamples.Paired(TestChangeKind.Modified, file, old, @new) with { ClassUnderTest = classUnderTest }];
    }

    /// <summary>One old test split into pieces in one file; the first piece is primary.</summary>
    public static IReadOnlyList<TestChange> Split(TestFacts old, params TestFacts[] pieces)
    {
        FileFacts file = RuleSamples.File(Path, old: [old], @new: pieces);
        TestVersion before = RuleSamples.Base(file, old);
        return [.. pieces.Select((piece, i) => new TestChange(TestChangeKind.Split, before, RuleSamples.Head(file, piece), TestPairing.Containment, 0.9, isPrimary: i == 0))];
    }

    /// <summary>Old tests merged into one in one file.</summary>
    public static IReadOnlyList<TestChange> Merge(TestFacts merged, params TestFacts[] sources)
    {
        FileFacts file = RuleSamples.File(Path, old: sources, @new: [merged]);
        TestVersion after = RuleSamples.Head(file, merged);
        return [.. sources.Select(source => new TestChange(TestChangeKind.Merged, RuleSamples.Base(file, source), after, TestPairing.Containment, 0.9))];
    }

    /// <summary>One modified test from the two assertion lists.</summary>
    public static IReadOnlyList<TestChange> Modified(AssertionFact[] old, AssertionFact[] @new) =>
        Modified(Test("Calculate", 10, old), Test("Calculate", 10, @new));

    /// <summary>
    /// Evaluates XP001 and runs Spec 004 §8's three harness checks on the same inputs, so every
    /// unit case is also a well-formedness, determinism and history case.
    /// </summary>
    public static IReadOnlyList<Finding> Run(IReadOnlyList<TestChange> changes)
    {
        RuleInputs inputs = new(TestChanges: changes);
        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
        return RuleHarness.Evaluate(Rule, inputs);
    }

    public static IReadOnlyList<Finding> Run(AssertionFact[] old, AssertionFact[] @new) => Run(Modified(old, @new));

    /// <summary>The single finding.</summary>
    public static Finding One(AssertionFact[] old, AssertionFact[] @new) => Assert.Single(Run(old, @new));

    /// <summary>The kinds of a finding's evidence, in order.</summary>
    public static string[] Kinds(Finding finding) => [.. finding.Evidence.Select(e => e.Kind)];

    public static Evidence Item(Finding finding, string kind) => Assert.Single(finding.Evidence, e => e.Kind == kind);

    public static long Whole(Evidence item, string key) => item.Data[key].WholeNumberValue;

    public static string Text(Evidence item, string key) => item.Data[key].TextValue;
}
