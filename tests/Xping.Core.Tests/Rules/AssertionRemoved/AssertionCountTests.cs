// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.AssertionRemoved.Xp001;

namespace Xping.Core.Tests.Rules.AssertionRemoved;

/// <summary>Spec 028 §4–§6: which groups are compared, how assertions count and match.</summary>
public sealed class AssertionCountTests
{
    [Fact]
    public void AnUnchangedTestIsNotCompared()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"), Equal(21, "tax"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee"));
        FileFacts file = RuleSamples.File(Xp001.Path, old: [old], @new: [@new]);

        Assert.Empty(Run([RuleSamples.Paired(TestChangeKind.Unchanged, file, old, @new)]));
    }

    [Fact]
    public void ADisabledVersionSkipsTheGroup()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"), Equal(21, "tax"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee")) with { Disabled = new DisabledFact { How = DisabledHow.CommentedOut } };

        Assert.Empty(Run(Modified(old, @new)));
    }

    [Fact]
    public void ASkippedTestIsStillCompared()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"), Equal(21, "tax"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee")) with
        {
            Skip = new SkipFact { How = SkipHow.Attribute, Reason = "flaky", Span = new Span { Line = 9, Column = 5, EndLine = 9, EndColumn = 30 } },
        };

        Finding finding = Assert.Single(Run(Modified(old, @new)));

        Assert.Equal("Assertion removed: `Assert.Equal(42, tax)`.", finding.Message);
    }

    [Fact]
    public void AllAssertionsRemovedIsOneFinding()
    {
        Finding all = One([Equal(20, "fee"), Equal(21, "tax"), Equal(22, "total")], []);
        Finding single = One([Equal(20, "fee")], []);

        Assert.Equal("All 3 assertions removed.", all.Message);
        Assert.Equal(["assertionCount", "assertionRemoved", "assertionRemoved", "assertionRemoved"], Kinds(all));
        Assert.Equal((3, 0), (Whole(Item(all, "assertionCount"), "oldCount"), Whole(Item(all, "assertionCount"), "newCount")));
        Assert.Equal("The assertion `Assert.Equal(42, fee)` removed.", single.Message);
    }

    [Fact]
    public void ARewrittenTestReportsUnmatchedNotRemoved()
    {
        Finding finding = One([Equal(20, "fee"), Equal(21, "tax"), Equal(22, "total")], [Equal(20, "amount")]);

        Assert.Equal("2 assertions removed while the test was rewritten.", finding.Message);
        Assert.Equal(["assertionCount", "assertionUnmatched", "assertionUnmatched", "assertionUnmatched"], Kinds(finding));
    }

    [Fact]
    public void AMergeCountsASharedCheckOnce()
    {
        TestFacts low = Test("FeeLow", 10, NotNull(12, "result"), Equal(13, "result.Fee"));
        TestFacts high = Test("FeeHigh", 50, NotNull(52, "result"), Equal(53, "result.Tax"));
        TestFacts merged = Test("Fee", 10, NotNull(12, "result"), Equal(13, "result.Fee"), Equal(14, "result.Tax"));

        Assert.Empty(Run(Merge(merged, low, high)));
    }

    [Fact]
    public void ASplitThatRepeatsAHelperStillReportsARemoval()
    {
        TestFacts old = Test("Fee", 10, Equal(13, "fee"), Equal(14, "tax")) with { HelperCalls = [Helper("AssertValid", 12)] };
        TestFacts low = Test("FeeLow", 10, Equal(13, "fee")) with { HelperCalls = [Helper("AssertValid", 12)] };
        TestFacts high = Test("FeeHigh", 50) with { HelperCalls = [Helper("AssertValid", 52)] };

        Finding finding = Assert.Single(Run(Split(old, low, high)));

        Assert.Equal("Assertion removed: `Assert.Equal(42, tax)`.", finding.Message);
    }

    [Fact]
    public void AnAlwaysSwallowedTwinIsNotANewSwallow()
    {
        AssertionFact swallowed = A(20, "fee", swallowed: true, expected: "42");

        Finding finding = One([swallowed, Equal(21, "fee"), Equal(22, "tax")], [swallowed, Equal(22, "tax")]);

        Assert.Equal(["assertionCount", "assertionRemoved"], Kinds(finding));
        Assert.Equal("Assertion removed: `Assert.Equal(42, fee)`.", finding.Message);
    }

    [Fact]
    public void MatchingPrefersTheSameAspect()
    {
        Finding finding = One(
            [Equal(20, "items", "expected"), Equal(21, "items", "3", SubjectAspect.Count)],
            [Equal(20, "items", "expected")]);

        Evidence removed = Item(finding, "assertionRemoved");
        Assert.Equal("Assert.Equal(3, items)", Text(removed, "text"));
        Assert.Equal("count", Text(removed, "aspect"));
    }

    [Fact]
    public void MatchingPrefersTheSameExpectation()
    {
        AssertionFact Contains(int line, string value) =>
            A(line, "s", AssertionLevel.Bounded, "xunit:Assert.Contains", expected: value, text: $"Assert.Contains({value}, s)");
        AssertionFact True(int line, string condition, AssertionLevel level, params NumericParameter[] parameters) =>
            A(line, "fee", level, "xunit:Assert.True", parameters: parameters, text: $"Assert.True({condition})");

        Finding contains = One([Contains(20, "\"a\""), Contains(21, "\"b\"")], [Contains(20, "\"b\"")]);
        Finding level = One(
            [True(20, "fee == 42", AssertionLevel.Exact), True(21, "fee > 0", AssertionLevel.Bounded, P(ParameterRole.LowerBound, 0))],
            [True(20, "fee > 0", AssertionLevel.Bounded, P(ParameterRole.LowerBound, 0))]);
        Finding bound = One(
            [True(20, "fee > 10", AssertionLevel.Bounded, P(ParameterRole.LowerBound, 10)), True(21, "fee > 0", AssertionLevel.Bounded, P(ParameterRole.LowerBound, 0))],
            [True(20, "fee > 0", AssertionLevel.Bounded, P(ParameterRole.LowerBound, 0))]);

        Assert.Equal("Assertion removed: `Assert.Contains(\"a\", s)`.", contains.Message);
        Assert.Equal(["assertionCount", "assertionRemoved"], Kinds(level));
        Assert.Equal("Assertion removed: `Assert.True(fee == 42)`.", level.Message);
        Assert.Equal(["assertionCount", "assertionRemoved"], Kinds(bound));
        Assert.Equal("Assertion removed: `Assert.True(fee > 10)`.", bound.Message);
    }

    [Fact]
    public void RootlessAssertionsMatchByMatcherOnly()
    {
        AssertionFact Rootless(int line, string matcher) => A(line, null, level: null, matcher: matcher, aspect: null, text: matcher + "()");

        Finding finding = One([Rootless(20, "lib:Foo"), Rootless(21, "lib:Bar")], [Rootless(20, "lib:Bar")]);

        Assert.Equal("Assertion removed: `lib:Foo()`.", finding.Message);
    }

    [Fact]
    public void AnAddedAssertionOffsetsARemovedOne() =>
        Assert.Empty(Run([Equal(20, "fee"), Equal(21, "tax")], [Equal(20, "fee"), Equal(21, "total")]));

    [Fact]
    public void ANewHelperCallHidesARemoval()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"), Equal(21, "tax"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee")) with { HelperCalls = [Helper("AssertTax", 21)] };

        Assert.Empty(Run(Modified(old, @new)));
    }

    [Fact]
    public void ARepeatedHelperCallCountsAsNew()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"), Equal(21, "tax")) with { HelperCalls = [Helper("AssertOk", 19)] };
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee")) with { HelperCalls = [Helper("AssertOk", 19), Helper("AssertOk", 21)] };

        Assert.Empty(Run(Modified(old, @new)));
    }

    [Fact]
    public void ARemovedHelperCallIsNotCounted()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee")) with { HelperCalls = [Helper("AssertOk", 21)] };
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee"));
        TestFacts oldWithTax = Test("Calculate", 10, Equal(20, "fee"), Equal(21, "tax")) with { HelperCalls = [Helper("AssertOk", 22)] };

        Assert.Empty(Run(Modified(old, @new)));
        Assert.Equal("Assertion removed: `Assert.Equal(42, tax)`.", Assert.Single(Run(Modified(oldWithTax, @new))).Message);
    }

    [Fact]
    public void AnUnrecognizedAssertionCountsButIsNotCompared()
    {
        Finding removed = One([Unrecognized(20)], []);

        Assert.Equal("The assertion `result.Should().BeSomethingNew(42)` removed.", removed.Message);
        Assert.Empty(Run([Equal(20, "fee")], [Unrecognized(20, "fee.Should().BeSomethingNew()")]));
    }

    [Fact]
    public void ATrivialReplacementIsARemoval()
    {
        AssertionFact alwaysTrue = A(20, null, AssertionLevel.Trivial, "xunit:Assert.True", aspect: null, text: "Assert.True(true)");
        AssertionFact selfEqual = A(20, "x", AssertionLevel.Trivial, "xunit:Assert.Equal", text: "Assert.Equal(x, x)");

        Finding first = One([Equal(20, "fee")], [alwaysTrue]);
        Finding second = One([Equal(20, "x")], [selfEqual]);

        Assert.Equal("The assertion `Assert.Equal(42, fee)` removed.", first.Message);
        Assert.Equal(1, Whole(Item(first, "assertionCount"), "newTrivial"));
        Assert.Equal("The assertion `Assert.Equal(42, x)` removed.", second.Message);
    }

    [Fact]
    public void ALoopedAssertionCountsOnce()
    {
        Finding finding = One([A(20, "item.Price", inLoop: true, expected: "42"), Equal(22, "total")], [Equal(22, "total")]);

        Assert.Equal(2, Whole(Item(finding, "assertionCount"), "oldCount"));
        Assert.Single(finding.Evidence, e => e.Kind == "assertionRemoved");
    }

    [Fact]
    public void AHelperAssertionCountsPerCallSite()
    {
        AssertionFact ViaHelper(int line) => A(line, "fee", viaHelper: "CheckFee", expected: "42");

        Finding finding = One([ViaHelper(20), ViaHelper(21)], [ViaHelper(20)]);

        Assert.Equal((2, 1), (Whole(Item(finding, "assertionCount"), "oldCount"), Whole(Item(finding, "assertionCount"), "newCount")));
    }

    [Fact]
    public void ATestSplitInTwoWithAllAssertionsKeptIsSilent()
    {
        TestFacts old = Test("Fee", 10, NotNull(12, "result"), Equal(13, "result.Fee"), Equal(14, "result.Tax"));
        TestFacts low = Test("FeeLow", 10, NotNull(12, "result"), Equal(13, "result.Fee"));
        TestFacts high = Test("FeeHigh", 50, NotNull(52, "result"), Equal(53, "result.Tax"));

        Assert.Empty(Run(Split(old, low, high)));
    }

    [Fact]
    public void ASplitThatLostAnAssertionIsOneFinding()
    {
        TestFacts old = Test("Fee", 10, Equal(13, "fee"), Equal(14, "tax"), Equal(15, "total"));
        TestFacts low = Test("FeeLow", 10, Equal(13, "fee"));
        TestFacts high = Test("FeeHigh", 50, Equal(53, "tax"));
        IReadOnlyList<TestChange> changes = Split(old, low, high);

        Finding finding = Assert.Single(Run(changes));

        Assert.Equal("Assertion removed: `Assert.Equal(42, total)`.", finding.Message);
        Assert.Equal(TestSubject.From(changes[0]), finding.Subject);
    }

    [Fact]
    public void AMergeIsComparedAgainstAllItsSources()
    {
        TestFacts low = Test("FeeLow", 10, Equal(13, "fee"));
        TestFacts high = Test("FeeHigh", 50, Equal(53, "tax"));
        TestFacts merged = Test("Fee", 10, Equal(13, "fee"));

        Finding finding = Assert.Single(Run(Merge(merged, low, high)));

        Assert.Equal("Assertion removed: `Assert.Equal(42, tax)`.", finding.Message);
        Assert.Contains(finding.Locations, l => l.Side == LocationSide.Base && l.Span?.Line == 53);
    }
}
