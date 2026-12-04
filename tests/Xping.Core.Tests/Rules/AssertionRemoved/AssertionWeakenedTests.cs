// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using static Xping.Core.Tests.Rules.AssertionRemoved.Xp001;

namespace Xping.Core.Tests.Rules.AssertionRemoved;

/// <summary>Spec 028 §6.3, §7, §8: swallows, level drops, loosened parameters, elapsed time.</summary>
public sealed class AssertionWeakenedTests
{
    // ── Swallow ──────────────────────────────────────────────────────────────

    [Fact]
    public void AnAssertionMovedIntoASwallowingCatchIsReported()
    {
        Finding finding = One([Equal(20, "fee")], [A(22, "fee", swallowed: true, expected: "42"), Equal(25, "tax")]);

        Assert.Equal("Assertion on `fee` is now inside a catch that swallows its failure.", finding.Message);
        Assert.Equal(["assertionSwallowed"], Kinds(finding));
        Assert.Equal((20, 22), (Whole(finding.Evidence[0], "oldLine"), Whole(finding.Evidence[0], "newLine")));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
    }

    [Fact]
    public void AnAlreadySwallowedAssertionIsNotReported()
    {
        AssertionFact swallowed = A(20, "fee", swallowed: true, expected: "42");

        Assert.Empty(Run([swallowed], [swallowed, Equal(25, "tax")]));
    }

    [Fact]
    public void ASwallowIsReportedWithANewHelperCall()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"));
        TestFacts @new = Test("Calculate", 10, A(22, "fee", swallowed: true, expected: "42")) with { HelperCalls = [Helper("AssertOk", 25)] };

        Finding finding = Assert.Single(Run(Modified(old, @new)));

        Assert.Equal(["assertionSwallowed"], Kinds(finding));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
    }

    [Fact]
    public void ASwallowIsFoundNextToANewUnrecognizedCheck()
    {
        Finding finding = One([Equal(20, "fee")], [A(22, "fee", swallowed: true, expected: "42"), Unrecognized(25)]);

        Assert.Equal(["assertionSwallowed"], Kinds(finding));
    }

    [Fact]
    public void AWholeTestMessageNeverCountsASwallow()
    {
        Finding finding = One([Equal(20, "fee"), Equal(21, "tax")], [A(22, "fee", swallowed: true, expected: "42")]);

        Assert.Equal("Assertion removed: `Assert.Equal(42, tax)` (and 1 more).", finding.Message);
        Assert.Equal(["assertionCount", "assertionRemoved", "assertionSwallowed"], Kinds(finding));
        Assert.Equal(1, Whole(Item(finding, "assertionCount"), "newSwallowed"));
    }

    // ── Levels ───────────────────────────────────────────────────────────────

    [Fact]
    public void AnEqualStrengthRewriteIsSilent() =>
        Assert.Empty(Run([Equal(20, "fee")], [A(20, "fee", matcher: "fluentassertions:Should().Be", expected: "42")]));

    [Fact]
    public void AnExpectedValueChangeIsNotXP001() =>
        Assert.Empty(Run([Equal(20, "fee", "42.5")], [Equal(20, "fee", "40")]));

    [Fact]
    public void AFlippedConditionIsNotXP001() =>
        Assert.Empty(Run(
            [A(20, "ok", matcher: "xunit:Assert.True", expected: "true", text: "Assert.True(ok)")],
            [A(20, "ok", matcher: "xunit:Assert.False", expected: "false", text: "Assert.False(ok)")]));

    [Fact]
    public void ALevelRiseIsSilent() =>
        Assert.Empty(Run([NotNull(20, "fee")], [Equal(20, "fee")]));

    [Fact]
    public void AspectPicksTheComparedAssertions()
    {
        AssertionFact range = A(21, "items", AssertionLevel.Bounded, "xunit:Assert.InRange", parameters: [P(ParameterRole.LowerBound, 1), P(ParameterRole.UpperBound, 9)]);
        AssertionFact notEmpty = A(20, "items", AssertionLevel.Shape, "xunit:Assert.NotEmpty", SubjectAspect.Count, text: "Assert.NotEmpty(items)");

        Finding finding = One([Equal(20, "items", "3", SubjectAspect.Count), range], [notEmpty, range]);

        Assert.Equal("Exact count → weak count check on `items`.", finding.Message);
    }

    [Fact]
    public void AnotherAspectIsTheFallback()
    {
        Finding finding = One([Equal(20, "items", "3", SubjectAspect.Count)], [NotNull(20, "items")]);

        Assert.Equal("Exact count → shape check on `items`.", finding.Message);
        Evidence drop = Item(finding, "levelDropped");
        Assert.Equal(("count", "value"), (Text(drop, "oldAspect"), Text(drop, "newAspect")));
    }

    [Fact]
    public void ADifferentRootIsNotCompared() =>
        Assert.Empty(Run([Equal(20, "fee")], [Above(20, "result")]));

    [Fact]
    public void ALevelDropNextToANewHelperCallIsMediumWithCeilingInfo()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"));
        TestFacts @new = Test("Calculate", 10, Above(20, "fee")) with { HelperCalls = [Helper("AssertFee", 21), Helper("AssertFee", 22)] };

        Finding finding = Assert.Single(Run(Modified(old, @new)));

        Assert.Equal((DetectionConfidence.Medium, PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Assert.Equal(["levelDropped", "unseenCheck"], Kinds(finding));
        Evidence unseen = Item(finding, "unseenCheck");
        Assert.Equal(["AssertFee"], unseen.Data["helperNames"].Items.Select(i => i.TextValue));
        Assert.Equal(0, Whole(unseen, "unrecognized"));
    }

    [Fact]
    public void ANewUnrecognizedAssertionMakesALevelDropMedium()
    {
        Finding finding = One([Equal(20, "fee")], [Above(20, "fee"), Unrecognized(21, "fee.Should().BeSomethingNew(42)")]);

        Assert.Equal((DetectionConfidence.Medium, PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Evidence unseen = Item(finding, "unseenCheck");
        Assert.False(unseen.Data.ContainsKey("helperNames"));
        Assert.Equal(1, Whole(unseen, "unrecognized"));
    }

    [Fact]
    public void ARemovedStrongerAssertionIsNotAlsoALevelDrop()
    {
        Finding finding = One([Equal(20, "fee"), Above(21, "fee")], [Above(20, "fee")]);

        Assert.Equal(["assertionCount", "assertionRemoved"], Kinds(finding));
    }

    [Fact]
    public void ASwallowIsNotAlsoALevelDrop()
    {
        Finding finding = One([Equal(20, "fee")], [A(22, "fee", swallowed: true, expected: "42"), NotNull(23, "fee")]);

        Assert.Equal(["assertionSwallowed"], Kinds(finding));
    }

    [Fact]
    public void ARemovedAspectIsNotAlsoALevelDrop()
    {
        AssertionFact notEmpty = A(20, "items", AssertionLevel.Shape, "xunit:Assert.NotEmpty", SubjectAspect.Count, text: "Assert.NotEmpty(items)");

        Finding finding = One([Equal(20, "items", "3", SubjectAspect.Count), Equal(21, "items", "expected")], [notEmpty]);

        Assert.Equal(["assertionCount", "assertionRemoved", "levelDropped"], Kinds(finding));
        Assert.Equal("Assert.Equal(expected, items)", Text(Item(finding, "assertionRemoved"), "text"));
        Assert.Equal("count", Text(Item(finding, "levelDropped"), "oldAspect"));
    }

    // ── Parameters ───────────────────────────────────────────────────────────

    [Fact]
    public void ToleranceFiresFromTwiceLooser()
    {
        Finding twice = One([Approx(20, 0.01)], [Approx(20, 0.02)]);

        Assert.Equal("Tolerance on `x` 2× looser (0.01 → 0.02).", twice.Message);
        Assert.Equal(2.0, Item(twice, "parameterLoosened").Data["ratio"].NumberValue);
        Assert.Empty(Run([Approx(20, 0.01)], [Approx(20, 0.015)]));
    }

    [Fact]
    public void AZeroToleranceLoosenedHasNoRatio()
    {
        Finding finding = One([Approx(20, 0)], [Approx(20, 0.5)]);

        Assert.Equal("Tolerance on `x` was exact, now 0.5.", finding.Message);
        Assert.False(Item(finding, "parameterLoosened").Data.ContainsKey("ratio"));
    }

    [Fact]
    public void AMaxCountFromZeroFires()
    {
        AssertionFact AtMost(int count) =>
            A(20, "gateway.Send", AssertionLevel.Bounded, "moq:Verify", SubjectAspect.Calls, parameters: [P(ParameterRole.MaxCount, count)]);

        Finding finding = One([AtMost(0)], [AtMost(5)]);

        Assert.Equal("Maximum call count on `gateway.Send` raised from 0 to 5.", finding.Message);
    }

    [Fact]
    public void APrecisionDropAlwaysFires()
    {
        AssertionFact Precise(int places) =>
            A(20, "x", AssertionLevel.Bounded, "xunit:Assert.Equal", parameters: [P(ParameterRole.Precision, places)]);

        Finding finding = One([Precise(3)], [Precise(2)]);

        Assert.Equal("Precision on `x` cut from 3 to 2 decimal places.", finding.Message);
    }

    [Fact]
    public void AnyLooserBoundFires()
    {
        Finding lower = One([Above(20, "fee", 100)], [Above(20, "fee", 99)]);
        Finding upper = One([Range(20, 1, 10)], [Range(20, 1, 10.5)]);

        Assert.Equal("Lower bound on `fee` lowered from 100 to 99.", lower.Message);
        Assert.Equal("Upper bound on `x` raised from 10 to 10.5.", upper.Message);
        Assert.False(Item(upper, "parameterLoosened").Data.ContainsKey("ratio"));
    }

    [Fact]
    public void ARemovedAssertionsBoundIsNotAlsoLoosened()
    {
        AssertionFact Greater(int line, string matcher, double bound) =>
            A(line, "fee", AssertionLevel.Bounded, matcher, parameters: [P(ParameterRole.LowerBound, bound)], text: $"{matcher}({bound})");

        Finding finding = One([Greater(20, "xunit:Assert.True", 100), Greater(21, "fluent:BeGreaterThan", 50)], [Greater(20, "fluent:BeGreaterThan", 0)]);

        Assert.Equal("xunit:Assert.True(100)", Text(Item(finding, "assertionRemoved"), "text"));
        Assert.Equal(50.0, Item(finding, "parameterLoosened").Data["oldValue"].NumberValue);
    }

    [Fact]
    public void AChangedExactCountIsNotXP001()
    {
        AssertionFact Times(double count) =>
            A(20, "gateway.Send", AssertionLevel.Exact, "moq:Verify", SubjectAspect.Calls, parameters: [P(ParameterRole.ExactCount, count)]);

        Assert.Empty(Run([Times(1)], [Times(2)]));
    }

    [Fact]
    public void ARoleOnOneSideOnlyIsNotCompared()
    {
        AssertionFact lowerOnly = A(20, "x", AssertionLevel.Bounded, "xunit:Assert.InRange", parameters: [P(ParameterRole.LowerBound, 1)], text: "Assert.InRange(x, 1, max)");

        Assert.Empty(Run([Range(20, 1, 10)], [lowerOnly]));
    }

    [Fact]
    public void TwoAssertionsWithTheRoleAreNotCompared()
    {
        AssertionFact Greater(int line, string matcher, double bound) =>
            A(line, "fee", AssertionLevel.Bounded, matcher, parameters: [P(ParameterRole.LowerBound, bound)]);

        Assert.Empty(Run(
            [Greater(20, "xunit:Assert.True", 100), Greater(21, "fluent:BeGreaterThan", 50)],
            [Greater(20, "xunit:Assert.True", 0), Greater(21, "fluent:BeGreaterThan", 0)]));
    }

    [Fact]
    public void ATighterParameterIsSilent() =>
        Assert.Empty(Run([Approx(20, 0.5)], [Approx(20, 0.001)]));

    [Fact]
    public void ALoosenedParameterNextToANewHelperCallIsMedium()
    {
        TestFacts old = Test("Calculate", 10, Approx(20, 0.001));
        TestFacts @new = Test("Calculate", 10, Approx(20, 0.5)) with { HelperCalls = [Helper("AssertClose", 21)] };

        Finding finding = Assert.Single(Run(Modified(old, @new)));

        Assert.Equal((DetectionConfidence.Medium, PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Assert.Equal(["parameterLoosened", "unseenCheck"], Kinds(finding));
    }

    // ── Elapsed time ─────────────────────────────────────────────────────────

    [Fact]
    public void AnElapsedUpperBoundIsLeftToXP002()
    {
        AssertionFact before = Under(20, 500);
        AssertionFact after = Under(20, 5000);

        Assert.Empty(Run(Modified(
            Test("Calculate", 10, before) with { Timeouts = [Elapsed(before, "sw.Elapsed")] },
            Test("Calculate", 10, after) with { Timeouts = [Elapsed(after, "sw.Elapsed", ms: 5000)] })));
    }

    [Fact]
    public void AnUnresolvedElapsedTimeoutKeepsTheBound()
    {
        AssertionFact before = Under(20, 500);
        AssertionFact after = Under(20, 5000);

        Finding oldUnresolved = Assert.Single(Run(Modified(
            Test("Calculate", 10, before) with { Timeouts = [Elapsed(before, "sw.Elapsed", TimeoutValueKind.Unresolved)] },
            Test("Calculate", 10, after) with { Timeouts = [Elapsed(after, "sw.Elapsed", ms: 5000)] })));
        Finding newAbsent = Assert.Single(Run(Modified(
            Test("Calculate", 10, before) with { Timeouts = [Elapsed(before, "sw.Elapsed")] },
            Test("Calculate", 10, after))));

        Assert.Equal("Upper bound on `sw.Elapsed` raised from 500 to 5000.", oldUnresolved.Message);
        Assert.Equal(oldUnresolved.Message, newAbsent.Message);
    }

    [Fact]
    public void TheOtherBoundOfAnElapsedInRangeStaysXP001()
    {
        AssertionFact before = Between(20, 100, 500);
        AssertionFact after = Between(20, 0, 5000);

        Finding finding = Assert.Single(Run(Modified(
            Test("Calculate", 10, before) with { Timeouts = [Elapsed(before, "sw.Elapsed")] },
            Test("Calculate", 10, after) with { Timeouts = [Elapsed(after, "sw.Elapsed", ms: 5000)] })));

        Assert.Equal("Lower bound on `sw.Elapsed` lowered from 100 to 0.", finding.Message);
        Assert.Equal(["parameterLoosened"], Kinds(finding));
    }

    [Fact]
    public void ARemovedElapsedAssertionStillCounts()
    {
        AssertionFact before = Under(20, 500);

        Finding finding = Assert.Single(Run(Modified(
            Test("Calculate", 10, before, Equal(21, "result")) with { Timeouts = [Elapsed(before, "sw.Elapsed")] },
            Test("Calculate", 10, Equal(21, "result")))));

        Assert.Equal("Assertion removed: `Assert.True(sw.Elapsed < 500)`.", finding.Message);
    }

    private static AssertionFact Approx(int line, double tolerance) =>
        A(line, "x", AssertionLevel.Bounded, "fluentassertions:BeApproximately", expected: "108.25", parameters: [P(ParameterRole.Tolerance, tolerance)],
            text: $"x.Should().BeApproximately(108.25, {tolerance})");

    private static AssertionFact Range(int line, double lower, double upper) =>
        A(line, "x", AssertionLevel.Bounded, "xunit:Assert.InRange", parameters: [P(ParameterRole.LowerBound, lower), P(ParameterRole.UpperBound, upper)],
            text: $"Assert.InRange(x, {lower}, {upper})");

    private static AssertionFact Under(int line, double ms) =>
        A(line, "sw.Elapsed", AssertionLevel.Bounded, "xunit:Assert.True", parameters: [P(ParameterRole.UpperBound, ms)], text: $"Assert.True(sw.Elapsed < {ms})");

    private static AssertionFact Between(int line, double lower, double upper) =>
        A(line, "sw.Elapsed", AssertionLevel.Bounded, "xunit:Assert.InRange", parameters: [P(ParameterRole.LowerBound, lower), P(ParameterRole.UpperBound, upper)],
            text: $"Assert.InRange(sw.Elapsed, {lower}, {upper})");
}
