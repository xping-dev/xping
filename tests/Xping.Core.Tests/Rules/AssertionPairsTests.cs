// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules;
using static Xping.Core.Tests.Rules.AssertionRemoved.Xp001;

namespace Xping.Core.Tests.Rules;

/// <summary>Spec 085 §4, §5.1: the pairing XP001 and XP009 share, and the same expectation.</summary>
public sealed class AssertionPairsTests
{
    [Fact]
    public void SameExpectationAndParametersArePreferredWithinAPass()
    {
        Assert.Equal([(1, 0)], Pairs([Contains(20, "\"a\""), Contains(21, "\"b\"")], [Contains(20, "\"b\"")]));
        Assert.Equal(
            [(0, 1), (1, 0)],
            Pairs([Contains(20, "\"a\""), Contains(21, "\"b\"")], [Contains(20, "\"b\""), Contains(21, "\"c\"")]));
    }

    [Fact]
    public void AnUnchangedBoundIsNotPairedWithAChangedNeighbour() =>
        Assert.Equal([(0, 1), (1, 0)], Pairs([Above(20, "fee", 10), Above(21, "fee", 0)], [Above(20, "fee", 0), Above(21, "fee", 5)]));

    [Fact]
    public void SameLevelIsPreferredBeforeAnyOther()
    {
        AssertionFact exact = A(20, "fee", AssertionLevel.Exact, "xunit:Assert.True", expected: "42");
        AssertionFact changed = A(21, "fee", AssertionLevel.Exact, "xunit:Assert.True", expected: "40");

        Assert.Equal([(0, 1)], Pairs([exact], [Above(20, "fee"), changed]));
    }

    [Fact]
    public void RoundsKeepXP001sCounts()
    {
        AssertionPairing pairing = AssertionPairs.Match(
            [Contains(20, "\"a\""), Contains(21, "\"b\""), Contains(22, "\"c\"")],
            [Contains(20, "\"c\""), Contains(21, "\"d\"")]);

        Assert.Equal((2, 1, 0), (pairing.Pairs.Count, pairing.UnmatchedOld.Count, pairing.UnmatchedNew.Count));
    }

    [Fact]
    public void AResolvedValueDecidesWhenBothSidesHaveOne()
    {
        Assert.False(Same(Name("want", "42.5"), Name("want", "40")));
        Assert.True(Same(Name("want", "42.5"), Name("expected", "42.5")));
    }

    [Fact]
    public void ARenamedUnresolvedLocalIsNotAChange()
    {
        Assert.True(Same(Name("want"), Name("expected")));
        Assert.False(Same(Name("Quotes.Standard().Fee"), Name("Quotes.Premium().Fee")));
    }

    [Fact]
    public void ALiteralMovedToATheoryParameterIsNotAChange() =>
        Assert.True(Same(Equal(20, "fee", "42.5"), Name("expected")));

    [Fact]
    public void ALiteralMovedToAConstantLocalIsTheSame()
    {
        Assert.True(Same(Equal(20, "fee", "42.5"), Name("want", "42.5")));
        Assert.False(Same(Equal(20, "fee", "42.5"), Name("want", "40")));
    }

    [Fact]
    public void AnUnresolvedSideFallsBackToTheFingerprint()
    {
        Assert.True(Same(Name("Fees.Standard", "42.5"), Name("Fees.Standard")));
        Assert.False(Same(Name("Fees.Standard", "42.5"), Name("Fees.Premium")));
    }

    [Fact]
    public void ExactCountIsPartOfTheExpectation()
    {
        AssertionFact Times(int count) => A(20, "gateway.Send", aspect: SubjectAspect.Calls, parameters: [P(ParameterRole.ExactCount, count)]);

        Assert.False(Same(Times(1), Times(2)));
        Assert.True(Same(Times(1), Times(1)));
    }

    [Fact]
    public void AnExceptionTypeIsComparedThoughItIsASingleName()
    {
        AssertionFact Throws(string type) => A(20, "act", aspect: SubjectAspect.Throws, expected: type, literal: false);

        Assert.False(Same(Throws("InvalidOperationException"), Throws("ArgumentException")));
    }

    private static AssertionFact Contains(int line, string value) => A(line, "s", AssertionLevel.Bounded, "xunit:Assert.Contains", expected: value);

    private static AssertionFact Name(string fingerprint, string? resolved = null) =>
        A(20, "fee", expected: fingerprint, literal: false, resolved: resolved);

    private static bool Same(AssertionFact a, AssertionFact b) => AssertionPairs.SameExpectation(a, b) && AssertionPairs.SameExpectation(b, a);

    private static (int, int)[] Pairs(AssertionFact[] old, AssertionFact[] @new) =>
        [.. AssertionPairs.Match(old, @new).Pairs.Select(p => (p.OldIndex, p.NewIndex))];
}
