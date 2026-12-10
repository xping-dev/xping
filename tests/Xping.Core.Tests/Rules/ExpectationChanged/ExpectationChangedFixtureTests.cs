// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Matching;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;
using Xping.Testing;

namespace Xping.Core.Tests.Rules.ExpectationChanged;

/// <summary>Spec 085 §9.1: the Spec 003 facts fixtures through the matcher and XP009.</summary>
public sealed class ExpectationChangedFixtureTests
{
    private static readonly string[] Firing = ["q17-expected-changed", "expected-local-changed"];

    public static TheoryData<string> SilentFixtures { get; } =
        [.. AssertionRemovedFixtureTests.Fixtures.Select(row => row.Data).Except(Firing, StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(SilentFixtures))]
    public void EveryOtherFixtureIsSilent(string fixture) => Assert.Empty(Xp009.Run(Changes(fixture)));

    [Fact]
    public void TheQ17FixtureFollowsTheClassUnderTestFlag()
    {
        Finding changed = Q17(new ClassUnderTestChange("FeeCalculator", true, ["src/Billing/FeeCalculator.cs"]));

        Assert.Equal("Behaviour change in `FeeCalculator`: expected value on `fee` changed from `42.5` to `40`. Confirm it's intended.", changed.Message);
        Assert.Equal(["expectedChanged", "classUnderTest"], Xp001.Kinds(changed));
        Evidence item = changed.Evidence[0];
        Assert.Equal(("42.5", "40", "exact"), (Xp001.Text(item, "oldExpected"), Xp001.Text(item, "newExpected"), Xp001.Text(item, "level")));
        Assert.Equal("xunit:Assert.Equal", Xp001.Text(item, "newMatcher"));
        Assert.True(changed.Evidence[1].Data["changed"].BooleanValue);
        Assert.Equal(["src/Billing/FeeCalculator.cs"], changed.Evidence[1].Data["paths"].Items.Select(i => i.TextValue));

        Assert.Equal(
            "Expected value on `fee` changed from `42.5` to `40` with no change to `FeeCalculator`. Was the old value wrong?",
            Q17(new ClassUnderTestChange("FeeCalculator", false, [])).Message);
        Assert.All(
            [Q17(new ClassUnderTestChange("FeeCalculator", null, [])), Q17(null)],
            f => Assert.Equal("Expected value on `fee` changed from `42.5` to `40`.", f.Message));
    }

    [Fact]
    public void TheLocalFixtureReadsTheResolvedValues() =>
        Assert.Equal(
            [
                "Expected value on `fee` changed from `42.5` to `40`.",
                "Expected value on `invoice.Currency` changed from `\"EUR\"` to `\"USD\"`.",
            ],
            Xp009.Run(Changes("expected-local-changed")).Select(f => f.Message).Order(StringComparer.Ordinal));

    private static Finding Q17(ClassUnderTestChange? flag) =>
        Assert.Single(Xp009.Run([.. Changes("q17-expected-changed").Select(c => c with { ClassUnderTest = flag })]));

    private static IReadOnlyList<TestChange> Changes(string fixture)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(RepositoryPaths.Combine("samples", "facts", fixture, "facts.json")));
        return TestChangeMatcher.Match(facts, TestContext.Current.CancellationToken).Changes;
    }
}
