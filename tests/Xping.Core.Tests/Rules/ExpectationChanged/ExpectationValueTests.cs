// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;
using static Xping.Core.Tests.Rules.AssertionRemoved.Xp001;
using static Xping.Core.Tests.Rules.ExpectationChanged.Xp009;

namespace Xping.Core.Tests.Rules.ExpectationChanged;

/// <summary>Spec 085 §4, §5: which pairs and which groups fire.</summary>
public sealed class ExpectationValueTests
{
    // ── Values ───────────────────────────────────────────────────────────────

    [Fact]
    public void AChangedLiteralFires()
    {
        Finding finding = Xp009.One([Equal(20, "fee", "42.5")], [Equal(22, "fee", "40")]);

        Assert.Equal("Expected value on `fee` changed from `42.5` to `40`.", finding.Message);
        Evidence item = Assert.Single(finding.Evidence);
        Assert.Equal("expectedChanged", item.Kind);
        Assert.Equal(("fee", "value", "exact"), (Text(item, "root"), Text(item, "aspect"), Text(item, "level")));
        Assert.Equal(("42.5", "40"), (Text(item, "oldExpected"), Text(item, "newExpected")));
        Assert.Equal((20, 22), (Whole(item, "oldLine"), Whole(item, "newLine")));
        Assert.Equal(("Assert.Equal(42.5, fee)", "Assert.Equal(40, fee)"), (Text(item, "oldText"), Text(item, "newText")));
        Assert.False(item.Data.ContainsKey("oldResolved"));
    }

    [Fact]
    public void AChangedConstantLocalFires()
    {
        Finding finding = Xp009.One([Named(20, "fee", "want", "42.5")], [Named(20, "fee", "want", "40")]);

        Assert.Equal("Expected value on `fee` changed from `42.5` to `40`.", finding.Message);
        Evidence item = Item(finding, "expectedChanged");
        Assert.Equal(("want", "want"), (Text(item, "oldExpected"), Text(item, "newExpected")));
        Assert.Equal(("42.5", "40"), (Text(item, "oldResolved"), Text(item, "newResolved")));
    }

    [Fact]
    public void AChangedConstFieldFires()
    {
        Finding finding = Xp009.One(
            [Named(20, "invoice.Currency", "Currency", "\"EUR\"")],
            [Named(20, "invoice.Currency", "Currency", "\"USD\"")]);

        Assert.Equal("Expected value on `invoice.Currency` changed from `\"EUR\"` to `\"USD\"`.", finding.Message);
    }

    [Fact]
    public void AFlippedConditionFires()
    {
        Finding finding = Xp009.One(
            [A(20, "ok", matcher: "xunit:Assert.True", expected: "true")],
            [A(20, "ok", matcher: "xunit:Assert.False", expected: "false")]);

        Assert.Equal("Expected value on `ok` changed from `true` to `false`.", finding.Message);
        Evidence item = Item(finding, "expectedChanged");
        Assert.Equal(("xunit:Assert.True", "xunit:Assert.False"), (Text(item, "oldMatcher"), Text(item, "newMatcher")));
    }

    [Fact]
    public void AChangedExceptionTypeFiresWithoutValues()
    {
        AssertionFact Throws(string type) =>
            A(20, "sut.Pay()", matcher: "xunit:Assert.Throws", aspect: SubjectAspect.Throws, expected: type, literal: false, text: $"Assert.Throws<{type}>(() => sut.Pay())");

        Finding finding = Xp009.One([Throws("InvalidOperationException")], [Throws("ArgumentException")]);

        Assert.Equal("Expected exception of `Assert.Throws<ArgumentException>(() => sut.Pay())` changed.", finding.Message);
        Assert.Equal("throws", Text(Item(finding, "expectedChanged"), "aspect"));
    }

    [Fact]
    public void AChangedExactCountFires()
    {
        Finding finding = Xp009.One([Times(20, 1)], [Times(21, 2)]);

        Assert.Equal("Exact call count on `gateway.Send` changed from 1 to 2.", finding.Message);
        Evidence item = Assert.Single(finding.Evidence);
        Assert.Equal("exactCountChanged", item.Kind);
        Assert.Equal((1, 2), (Whole(item, "oldCount"), Whole(item, "newCount")));
    }

    [Fact]
    public void AnExactCountOfAnotherAspectIsNotACallCount()
    {
        AssertionFact Count(int count) => A(20, "items", aspect: SubjectAspect.Count, parameters: [P(ParameterRole.ExactCount, count)]);

        Assert.Equal("Exact count on `items` changed from 1 to 2.", Xp009.One([Count(1)], [Count(2)]).Message);
    }

    [Fact]
    public void AChangedCountReadsAsACount() =>
        Assert.Equal(
            "Expected count of `items` changed from `3` to `4`.",
            Xp009.One([Equal(20, "items", "3", SubjectAspect.Count)], [Equal(20, "items", "4", SubjectAspect.Count)]).Message);

    [Fact]
    public void ADifferentLibraryAtTheSameLevelIsCompared() =>
        Assert.Equal(
            "Expected value on `fee` changed from `42.5` to `40`.",
            Xp009.One([Equal(20, "fee", "42.5")], [A(20, "fee", matcher: "fluentassertions:Should().Be", expected: "40")]).Message);

    [Fact]
    public void ALevelDropIsNotXP009() =>
        Assert.Empty(Xp009.Run([Equal(20, "fee")], [A(20, "fee", AssertionLevel.Bounded, expected: "40")]));

    [Fact]
    public void ALevelRiseIsNotXP009() =>
        Assert.Empty(Xp009.Run([A(20, "fee", AssertionLevel.Bounded, expected: "40")], [Equal(20, "fee")]));

    [Fact]
    public void AnotherAspectIsNotCompared() =>
        Assert.Empty(Xp009.Run([Equal(20, "items", "3", SubjectAspect.Count)], [Equal(20, "items", "4")]));

    [Fact]
    public void ASwallowedPairIsNotCompared()
    {
        AssertionFact[] old = [Equal(20, "fee", "42")];
        AssertionFact[] @new = [A(20, "fee", expected: "40", swallowed: true)];

        Assert.Empty(Xp009.Run(old, @new));
        Assert.Empty(Xp009.Run([A(20, "fee", expected: "42", swallowed: true)], @new));
    }

    [Fact]
    public void ARootlessPairIsNotCompared() =>
        Assert.Empty(Xp009.Run([A(20, null, aspect: null, expected: "42")], [A(20, null, aspect: null, expected: "40")]));

    [Theory]
    [InlineData(10, 0)]
    [InlineData(0, 10)]
    public void BoundsAreNeverXP009(double before, double after) =>
        Assert.Empty(Xp009.Run([Above(20, "fee", before)], [Above(20, "fee", after)]));

    [Fact]
    public void ALooserToleranceWithAChangedValueFiresBothRules()
    {
        AssertionFact Approx(string value, double tolerance) =>
            A(20, "x", AssertionLevel.Bounded, "fluentassertions:BeApproximately", expected: value, parameters: [P(ParameterRole.Tolerance, tolerance)]);
        IReadOnlyList<TestChange> changes = Modified([Approx("108.25", 0.001)], [Approx("110", 0.5)]);

        Assert.Equal(["parameterLoosened"], Kinds(Assert.Single(Xp001.Run(changes))));
        Assert.Equal("Expected value on `x` changed from `108.25` to `110`.", Assert.Single(Xp009.Run(changes)).Message);
    }

    [Fact]
    public void ARemovedAssertionIsNotAChange() =>
        Assert.Empty(Xp009.Run([Equal(20, "fee", "42"), Equal(21, "fee", "40")], [Equal(20, "fee", "40")]));

    [Fact]
    public void AnAddedAssertionIsNotAChange() =>
        Assert.Empty(Xp009.Run([Equal(20, "fee", "42")], [Equal(20, "fee", "40"), Equal(21, "fee", "42")]));

    [Fact]
    public void OneSideWithoutExpectedIsNotCompared() =>
        Assert.Empty(Xp009.Run([Equal(20, "fee")], [A(20, "fee")]));

    // ── Groups ───────────────────────────────────────────────────────────────

    [Fact]
    public void AnUnchangedTestIsNotCompared()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee", "42"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee", "40"));

        Assert.Empty(Xp009.Run([RuleSamples.Paired(TestChangeKind.Unchanged, RuleSamples.File(Xp001.Path, old: [old], @new: [@new]), old, @new)]));
    }

    [Fact]
    public void ADisabledVersionSkipsTheGroup()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee", "42"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee", "40")) with { Disabled = new DisabledFact { How = DisabledHow.CommentedOut } };

        Assert.Empty(Xp009.Run(Modified(old, @new)));
    }

    [Fact]
    public void ASplitThatRepeatsTheValueIsSilent() =>
        Assert.Empty(Xp009.Run(Split(
            Test("All", 10, Equal(20, "fee", "42"), Equal(21, "tax", "8")),
            Test("Fee", 10, Equal(20, "fee", "42")),
            Test("Tax", 50, Equal(60, "fee", "42"), Equal(61, "tax", "8")))));

    [Fact]
    public void ASplitThatKeepsTheValueInOnePieceIsSilent() =>
        Assert.Empty(Xp009.Run(Split(
            Test("All", 10, Named(20, "fee", "want", "42")),
            Test("Other", 10, Named(20, "fee", "want", "40")),
            Test("Same", 50, Named(60, "fee", "want", "42")))));

    [Fact]
    public void ASplitWhoseOnlyPieceWithTheRootChangesTheValueFires()
    {
        Finding finding = Assert.Single(Xp009.Run(Split(
            Test("All", 10, Equal(20, "fee", "42"), Equal(21, "tax", "8")),
            Test("Tax", 10, Equal(20, "tax", "8")),
            Test("Fee", 50, Equal(60, "fee", "40")))));

        Assert.Equal("Expected value on `fee` changed from `42` to `40`.", finding.Message);
        Assert.EndsWith(".Tax", ((TestSubject)finding.Subject).Name, StringComparison.Ordinal);
        Assert.Equal(60, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void AMergeIsComparedAgainstAllItsSources()
    {
        TestFacts first = Test("First", 10, Equal(20, "fee", "42"));
        TestFacts second = Test("Second", 50, Equal(60, "tax", "8"));

        Assert.Empty(Xp009.Run(Merge(Test("All", 10, Equal(20, "fee", "42"), Equal(21, "tax", "8")), first, second)));
        Assert.Equal(
            "Expected value on `tax` changed from `8` to `9`.",
            Assert.Single(Xp009.Run(Merge(Test("All", 10, Equal(20, "fee", "42"), Equal(21, "tax", "9")), first, second))).Message);
    }
}
