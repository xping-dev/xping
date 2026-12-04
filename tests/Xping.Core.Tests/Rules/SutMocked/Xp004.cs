// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Rules.SutMocked;
using Xping.Core.Tests.Rules.AssertionRemoved;
using GuessFact = Xping.Core.Facts.ClassUnderTest;

namespace Xping.Core.Tests.Rules.SutMocked;

/// <summary>
/// XP004's unit-case builder (Spec 031 §10.2), on top of Spec 028's: mocks with setups,
/// constructions with <c>actedOn</c>, value origins and class-under-test guesses, built in code.
/// No Roslyn.
/// </summary>
internal static class Xp004
{
    public const string FilePath = Xp001.Path;
    public const string Prefix = "Acme.Tests.FeeTests.";

    public static SutMockedRule Rule { get; } = new();

    public static Span At(int line, int column = 9, int endColumn = 60) =>
        new() { Line = line, Column = column, EndLine = line, EndColumn = endColumn };

    /// <summary>A Moq mock of <paramref name="type"/> held by <paramref name="variable"/>.</summary>
    public static MockFact Mock(
        string variable = "calculator",
        string type = "IFeeCalculator",
        int line = 12,
        bool partial = false,
        string library = "moq",
        string? text = null,
        params MockSetup[] setups) =>
        new()
        {
            Variable = variable,
            Type = type,
            Library = library,
            Partial = partial,
            Setups = setups,
            Span = At(line),
            Text = text ?? (partial ? $"new Mock<{type}> {{ CallBase = true }}" : $"new Mock<{type}>()"),
        };

    /// <summary>A setup of <paramref name="member"/> that returns <paramref name="returns"/>.</summary>
    public static MockSetup Setup(string member = "Calculate", string? returns = "42.5", int line = 13) =>
        new()
        {
            Member = member,
            Returns = returns is null ? null : new ExpectedValue { Fingerprint = returns, Literal = true },
            Span = At(line),
        };

    /// <summary>A construction, acted on unless told otherwise.</summary>
    public static ConstructionFact Real(
        string type = "FeeCalculator",
        string? variable = "calculator",
        ConstructionVia via = ConstructionVia.New,
        bool actedOn = true,
        int line = 11) =>
        new() { Type = type, Variable = variable, Via = via, ActedOn = actedOn, Span = At(line) };

    public static GuessFact Guess(string type = "FeeCalculator", Confidence confidence = Confidence.High, params ClassUnderTestSignal[] from) =>
        new() { Type = type, Confidence = confidence, From = from.Length == 0 ? [ClassUnderTestSignal.Name] : from };

    /// <summary><c>Assert.Equal(expected, root)</c> on a value from mock <paramref name="mock"/>.</summary>
    public static AssertionFact FromMock(int line, string root = "fee", string mock = "calculator", string expected = "42.5") =>
        Xp001.Equal(line, root, expected) with { ValueOrigin = new ValueOrigin { Kind = ValueOriginKind.MockReturn, Mock = mock } };

    /// <summary><c>Assert.Equal(expected, root)</c> on a value from a real call.</summary>
    public static AssertionFact FromRealCall(int line, string root = "fee", string expected = "42.5") =>
        Xp001.Equal(line, root, expected) with { ValueOrigin = new ValueOrigin { Kind = ValueOriginKind.RealCall } };

    /// <summary>A test with the given facts.</summary>
    public static TestFacts Test(
        string name = "Calculate",
        int line = 10,
        MockFact[]? mocks = null,
        ConstructionFact[]? constructions = null,
        AssertionFact[]? assertions = null,
        GuessFact? guess = null) =>
        Xp001.Test(name, line, assertions ?? []) with
        {
            Mocks = mocks ?? [],
            Constructions = constructions ?? [],
            ClassUnderTest = guess,
        };

    /// <summary>Problem 2's old test: acts on a real <c>FeeCalculator</c> and asserts its result.</summary>
    public static TestFacts RealTest(string name = "Calculate", int line = 10) =>
        Test(name, line, constructions: [Real(line: line + 1)], assertions: [FromRealCall(line + 5)], guess: Guess());

    /// <summary>Problem 2's new test: mocks <c>IFeeCalculator</c> and asserts what the mock returns.</summary>
    public static TestFacts HollowTest(string name = "Calculate", int line = 10) =>
        Test(
            name,
            line,
            mocks: [Mock(line: line + 2, setups: Setup(line: line + 3))],
            assertions: [FromMock(line + 5)],
            guess: Guess());

    public static TestFacts Disabled(this TestFacts test) => test with { Disabled = new DisabledFact { How = DisabledHow.CommentedOut } };

    /// <summary>One modified test.</summary>
    public static IReadOnlyList<TestChange> Modified(TestFacts old, TestFacts @new, ClassUnderTestChange? classUnderTest = null) =>
        Xp001.Modified(old, @new, classUnderTest);

    /// <summary>Added tests in one new file.</summary>
    public static IReadOnlyList<TestChange> Added(params TestFacts[] tests)
    {
        FileFacts file = RuleSamples.File(FilePath, FileChangeStatus.Added, @new: tests);
        return [.. tests.Select(t => RuleSamples.Added(file, t))];
    }

    /// <summary>
    /// Evaluates XP004 and runs Spec 004 §8's three harness checks on the same inputs, so every
    /// unit case is also a harness case.
    /// </summary>
    public static IReadOnlyList<Finding> Run(IReadOnlyList<TestChange> changes)
    {
        RuleInputs inputs = new(TestChanges: changes);
        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
        return RuleHarness.Evaluate(Rule, inputs);
    }

    public static IReadOnlyList<Finding> Run(TestFacts old, TestFacts @new) => Run(Modified(old, @new));

    public static Finding One(TestFacts old, TestFacts @new) => Assert.Single(Run(old, @new));

    public static string[] Kinds(Finding finding) => [.. finding.Evidence.Select(e => e.Kind)];

    public static Evidence Item(Finding finding, string kind) => Assert.Single(finding.Evidence, e => e.Kind == kind);

    public static string Text(Evidence item, string key) => item.Data[key].TextValue;

    public static bool Flag(Evidence item, string key) => item.Data[key].BooleanValue;

    public static long Whole(Evidence item, string key) => item.Data[key].WholeNumberValue;

    public static string Name(Finding finding) => ((TestSubject)finding.Subject).Name;
}
