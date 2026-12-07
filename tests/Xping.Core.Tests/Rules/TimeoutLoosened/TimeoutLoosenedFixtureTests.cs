// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Matching;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Rules.TimeoutLoosened;

/// <summary>Spec 029 §12.1: the Spec 003 facts fixtures through the matcher and XP002.</summary>
public sealed class TimeoutLoosenedFixtureTests
{
    public static TheoryData<string> Fixtures { get; } =
    [
        .. Directory.GetDirectories(RepositoryPaths.Combine("samples", "facts"))
            .Where(d => File.Exists(System.IO.Path.Combine(d, "facts.json")))
            .Select(d => System.IO.Path.GetFileName(d))
            .Order(StringComparer.Ordinal),
    ];

    public static TheoryData<string> SilentFixtures { get; } =
        [.. Fixtures.Select(row => row.Data).Where(f => f != "problem1-timeout")];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixturePassesTheHarness(string fixture)
    {
        RuleInputs inputs = new(TestChanges: Changes(fixture));

        RuleHarness.AssertWellFormed(Xp002.Rule, inputs);
        RuleHarness.AssertDeterministic(Xp002.Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Xp002.Rule, inputs);
    }

    [Fact]
    public void TheProblem1FixtureReportsTheRaise()
    {
        Finding finding = Assert.Single(Run("problem1-timeout"));

        Assert.EndsWith(".OrderService_ProcessesBatch_Under250ms", ((TestSubject)finding.Subject).Name, StringComparison.Ordinal);
        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms).", finding.Message);
        Evidence change = Xp002.Change(finding);
        Assert.Equal(("raised", "cancellationToken"), (change.Data["change"].TextValue, change.Data["source"].TextValue));
        Assert.Equal((250.0, 2000.0, 8.0), (change.Data["oldMs"].NumberValue, change.Data["newMs"].NumberValue, change.Data["ratio"].NumberValue));
    }

    [Theory]
    [MemberData(nameof(SilentFixtures))]
    public void OtherFixturesAreSilent(string fixture) => Assert.Empty(Run(fixture));

    private static IReadOnlyList<TestChange> Changes(string fixture)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(RepositoryPaths.Combine("samples", "facts", fixture, "facts.json")));
        return TestChangeMatcher.Match(facts, TestContext.Current.CancellationToken).Changes;
    }

    private static IReadOnlyList<Finding> Run(string fixture) =>
        RuleHarness.Evaluate(Xp002.Rule, new RuleInputs(TestChanges: Changes(fixture)));
}
