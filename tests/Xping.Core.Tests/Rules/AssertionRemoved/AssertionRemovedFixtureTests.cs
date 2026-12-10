// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Matching;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Rules.AssertionRemoved;

/// <summary>Spec 028 §11.1: the Spec 003 facts fixtures through the matcher and XP001.</summary>
public sealed class AssertionRemovedFixtureTests
{
    public static TheoryData<string> Fixtures { get; } =
    [
        .. Directory.GetDirectories(RepositoryPaths.Combine("samples", "facts"))
            .Where(d => File.Exists(System.IO.Path.Combine(d, "facts.json")))
            .Select(d => System.IO.Path.GetFileName(d))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixturePassesTheHarness(string fixture)
    {
        RuleInputs inputs = new(TestChanges: Changes(fixture));

        RuleHarness.AssertWellFormed(Xp001.Rule, inputs);
        RuleHarness.AssertDeterministic(Xp001.Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Xp001.Rule, inputs);
    }

    [Fact]
    public void TheProblem2FixtureReportsThreeRemovedAssertions()
    {
        Finding finding = Assert.Single(Run("problem2-hollowed"));

        Assert.EndsWith(".Calculate_StandardOrder_AppliesFeeAndTax", ((TestSubject)finding.Subject).Name, StringComparison.Ordinal);
        Assert.Equal("3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more.", finding.Message);
        Assert.Equal(["assertionCount", "assertionRemoved", "assertionRemoved", "assertionRemoved"], Xp001.Kinds(finding));
        Evidence count = finding.Evidence[0];
        Assert.Equal((4, 1), (Xp001.Whole(count, "oldCount"), Xp001.Whole(count, "newCount")));
    }

    [Fact]
    public void TheFourQ9ExamplesFireWithTheirMessages()
    {
        Assert.Equal("Exact value → lower bound 0 on `fee`.", Message("q9-exact-to-positive"));
        Assert.Equal("Exact count → weak count check on `items`.", Message("q9-count-to-not-empty"));
        Assert.Equal("Exact exception type → any exception on `sut.Pay(invoice)`.", Message("q9-throws-to-throwsany"));
        Assert.Equal("Tolerance on `x` 500× looser (0.001 → 0.5).", Message("q9-tolerance"));
    }

    [Fact]
    public void TheBoundLoosenedFixtureHasTwoFindings()
    {
        string[] messages = [.. Run("bound-loosened").Select(f => f.Message)];

        Assert.Equal(2, messages.Length);
        Assert.Contains("Lower bound on `fee` lowered from 100 to 0.", messages);
        Assert.Contains(messages, m => m.StartsWith("Lower bound on `x` lowered from", StringComparison.Ordinal) && m.EndsWith(" (and 1 more).", StringComparison.Ordinal));
    }

    [Fact]
    public void TheJestFixtureReportsTwoLevelDrops()
    {
        IReadOnlyList<Finding> findings = Run("jest-weakened");

        Assert.Equal(2, findings.Count);
        Assert.Equal("Exact value → shape check on `total`.", Single(findings, "sums the item prices").Message);
        Assert.Equal("Exact count → not-empty check on `items`.", Single(findings, "lists every item").Message);
    }

    [Theory]
    [InlineData("helper-moved")]
    [InlineData("equal-strength-rewrite")]
    [InlineData("q17-expected-changed")]
    [InlineData("expectation-unchanged")]
    [InlineData("expected-local-changed")]
    [InlineData("renamed-reformatted")]
    [InlineData("disabled")]
    [InlineData("suppressed")]
    [InlineData("problem1-timeout")]
    public void FixturesWithoutAWeakeningAreSilent(string fixture) => Assert.Empty(Run(fixture));

    private static IReadOnlyList<TestChange> Changes(string fixture)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(RepositoryPaths.Combine("samples", "facts", fixture, "facts.json")));
        return TestChangeMatcher.Match(facts, TestContext.Current.CancellationToken).Changes;
    }

    private static IReadOnlyList<Finding> Run(string fixture) =>
        RuleHarness.Evaluate(Xp001.Rule, new RuleInputs(TestChanges: Changes(fixture)));

    private static string Message(string fixture) => Assert.Single(Run(fixture)).Message;

    private static Finding Single(IReadOnlyList<Finding> findings, string name) =>
        Assert.Single(findings, f => ((TestSubject)f.Subject).Name.EndsWith(name, StringComparison.Ordinal));
}
