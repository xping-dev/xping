// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Assertions;
using Xping.Core.Facts;
using static Xping.Analyzers.CSharp.Tests.Assertions.AssertionHarness;

namespace Xping.Analyzers.CSharp.Tests.Assertions;

/// <summary>NUnit's constraint model (Spec 013 §6.3), through <c>Assert.That</c>.</summary>
public sealed class ConstraintReaderTests
{
    [Theory]
    [InlineData("Is.EqualTo(30m)", "Is.EqualTo", "exact", "30")]
    [InlineData("Is.Not.EqualTo(30m)", "Is.Not.EqualTo", "shape", null)]
    [InlineData("Is.EqualTo(30m).Within(0.5)", "Is.EqualTo.Within", "bounded", "30")]
    [InlineData("Is.EqualTo(30m).Within(1).Percent", "Is.EqualTo.Within", "bounded", "30")]
    [InlineData("Is.EqualTo(\"a\").IgnoreCase", "Is.EqualTo.IgnoreCase", "bounded", "\"a\"")]
    [InlineData("Is.EqualTo(Expected).Using(new TotalComparer())", "Is.EqualTo", "exact", "Expected")]
    [InlineData("Is.EqualTo(Expected).AsCollection", "Is.EqualTo", "exact", "Expected")]
    [InlineData("Is.EqualTo(30m).After(5).Seconds.PollEvery(100)", "Is.EqualTo", "exact", "30")]
    [InlineData("Is.Null", "Is.Null", "exact", "null")]
    [InlineData("Is.Not.Null", "Is.Not.Null", "shape", null)]
    [InlineData("Is.TypeOf<PaidCart>()", "Is.TypeOf", "shape", "PaidCart")]
    [InlineData("Is.TypeOf(typeof(PaidCart))", "Is.TypeOf", "shape", "PaidCart")]
    public void AConstraintGivesItsLevelAndAPathMatcher(string constraint, string path, string level, string? expected)
    {
        AssertionFact fact = OnlyFact($"Assert.That(cart.Total, {constraint});");

        Assert.Equal($"nunit:Assert.That({path})", fact.Matcher);
        Assert.Equal(Enum.Parse<AssertionLevel>(level, ignoreCase: true), fact.Level);
        Assert.Equal("cart.Total", fact.Subject?.Root);
        Assert.Equal(expected, fact.Expected?.Fingerprint);
    }

    [Fact]
    public void WithinGivesATolerance()
    {
        AssertionFact fact = OnlyFact("Assert.That(rate, Is.EqualTo(1.08).Within(0.01));");
        Assert.Equal([new NumericParameter { Role = ParameterRole.Tolerance, Value = 0.01 }], fact.Parameters);

        AssertionFact percent = OnlyFact("Assert.That(rate, Is.EqualTo(1.08).Within(1).Percent);");
        Assert.Empty(percent.Parameters);
    }

    [Theory]
    [InlineData("Has.Count.EqualTo(3)", "exact")]
    [InlineData("Has.Length.EqualTo(3)", "exact")]
    [InlineData("Has.Exactly(3).Items", "exact")]
    [InlineData("Has.Count.GreaterThan(0)", "shape")]
    [InlineData("Has.Count.AtLeast(1)", "shape")]
    [InlineData("Is.Not.Empty", "shape")]
    [InlineData("Has.Count.AtLeast(0)", "trivial")]
    public void CountPrefixesCheckTheCount(string constraint, string level)
    {
        AssertionFact fact = OnlyFact($"Assert.That(cart.Items, {constraint});");

        Assert.Equal(new AssertionSubject { Root = "cart.Items", Aspect = SubjectAspect.Count }, fact.Subject);
        Assert.Equal(Enum.Parse<AssertionLevel>(level, ignoreCase: true), fact.Level);
    }

    [Fact]
    public void AndMergesLikeInRangeAndOrKeepsTheWeakest()
    {
        AssertionFact and = OnlyFact("Assert.That(fee, Is.GreaterThanOrEqualTo(1).And.LessThanOrEqualTo(10));");
        AssertionFact inRange = OnlyFact("Assert.That(fee, Is.InRange(1, 10));");
        Assert.Equal(inRange.Level, and.Level);
        Assert.Equal(inRange.Parameters, and.Parameters);
        Assert.Equal("nunit:Assert.That(Is.GreaterThanOrEqualTo.And.LessThanOrEqualTo)", and.Matcher);

        AssertionFact ampersand = OnlyFact("Assert.That(fee, Is.GreaterThanOrEqualTo(1) & Is.LessThanOrEqualTo(10));");
        Assert.Equal(inRange.Parameters, ampersand.Parameters);

        AssertionFact or = OnlyFact("Assert.That(fee, Is.EqualTo(1).Or.EqualTo(2));");
        Assert.Equal(AssertionLevel.Bounded, or.Level);
        Assert.Equal("fee", or.Subject?.Root);
        Assert.Empty(or.Parameters);
        Assert.Null(or.Expected);

        AssertionFact bar = OnlyFact("Assert.That(fee, Is.Null | Is.Not.Null);");
        Assert.Equal(AssertionLevel.Shape, bar.Level);
    }

    [Fact]
    public void IsTrueReadsActualAsACondition()
    {
        AssertionFact bound = OnlyFact("Assert.That(cart.Total > 5, Is.True);");
        Assert.Equal(AssertionLevel.Bounded, bound.Level);
        Assert.Equal([new NumericParameter { Role = ParameterRole.LowerBound, Value = 5 }], bound.Parameters);

        AssertionFact flag = OnlyFact("Assert.That(cart.IsPaid, Is.False);");
        Assert.Equal(new ExpectedValue { Fingerprint = "false", Literal = true }, flag.Expected);

        AssertionFact notFalse = OnlyFact("Assert.That(cart.IsPaid, Is.Not.False);");
        Assert.Equal(new ExpectedValue { Fingerprint = "true", Literal = true }, notFalse.Expected);
    }

    [Fact]
    public void ThrowsConstraintsReadTheLambdaAsTheThrowingCode()
    {
        AssertionFact specific = OnlyFact("Assert.That(() => sut.Pay(cart), Throws.TypeOf<InvalidOperationException>());");
        Assert.Equal(new AssertionSubject { Root = "sut.Pay(cart)", Aspect = SubjectAspect.Throws }, specific.Subject);
        Assert.Equal(AssertionLevel.Exact, specific.Level);

        Assert.Equal(AssertionLevel.Shape, OnlyFact("Assert.That(() => sut.Pay(cart), Throws.InstanceOf<Exception>());").Level);
        Assert.Equal(AssertionLevel.Shape, OnlyFact("Assert.That(() => sut.Pay(cart), Throws.Exception);").Level);
        Assert.Equal(AssertionLevel.Shape, OnlyFact("Assert.That(() => sut.Pay(cart), Throws.Nothing);").Level);
        Assert.Equal("ArgumentNullException", OnlyFact("Assert.That(() => sut.Pay(null), Throws.ArgumentNullException);").Expected?.Fingerprint);
    }

    [Fact]
    public void WithMessageAndPropertyAreExtraAssertionsWithoutASubject()
    {
        IReadOnlyList<AssertionFact> facts = Single(NUnit(
            "Assert.That(() => sut.Pay(cart), Throws.TypeOf<ArgumentException>().With.Message.EqualTo(\"amount\"));")).Assertions;

        Assert.Equal(["nunit:Assert.That(Throws.TypeOf)", "nunit:Assert.That(With.Message.EqualTo)"], facts.Select(f => f.Matcher));
        Assert.Null(facts[1].Subject);
        Assert.Equal(AssertionLevel.Exact, facts[1].Level);

        AssertionFact property = OnlyFact("Assert.That(cart, Has.Property(\"Total\").GreaterThan(0));");
        Assert.Equal("nunit:Assert.That(Has.Property.GreaterThan)", property.Matcher);
        Assert.Null(property.Subject);
        Assert.Equal(AssertionLevel.Bounded, property.Level);
    }

    [Theory]
    [InlineData("Has.Some.EqualTo(3)", "Has.Some.EqualTo", "bounded")]
    [InlineData("Has.All.GreaterThan(0)", "Has.All.GreaterThan", "bounded")]
    [InlineData("Has.All.Not.Null", "Has.All.Not.Null", "shape")]
    public void ElementConstraintsAreAboutActual(string constraint, string path, string level)
    {
        AssertionFact fact = OnlyFact($"Assert.That(cart.Items, {constraint});");

        Assert.Equal($"nunit:Assert.That({path})", fact.Matcher);
        Assert.Equal(Enum.Parse<AssertionLevel>(level, ignoreCase: true), fact.Level);
        Assert.Equal("cart.Items", fact.Subject?.Root);
        Assert.Empty(fact.Parameters);
    }

    [Theory]
    [InlineData("var c = Is.EqualTo(3); Assert.That(cart.Total, c);")]
    [InlineData("Assert.That(cart.Total, new EqualConstraint(3));")]
    [InlineData("Assert.That(cart.Items, Is.Ordered.Descending);")]
    [InlineData("Assert.That(cart.Items, Has.No.Member(null));")]
    [InlineData("Assert.That(cart.Items, Is.Frobnicated);")]
    [InlineData("Assert.That(cart.Items, Has.Some.Frobnicated);")]
    public void AConstraintNotReadInFullIsUnrecognized(string body)
    {
        AssertionFact fact = OnlyFact(body);

        Assert.Null(fact.Matcher);
        Assert.Null(fact.Level);
    }

    [Fact]
    public void AConstraintInAHelperIsSubstituted()
    {
        AssertionFact fact = OnlyFact(
            "AssertTotal(cart, 30m);",
            "private static void AssertTotal(Cart c, decimal total) => Assert.That(c.Total, Is.EqualTo(total).Within(0.01));");

        Assert.Equal("cart.Total", fact.Subject?.Root);
        Assert.Equal(new ExpectedValue { Fingerprint = "30", Literal = true }, fact.Expected);
        Assert.Equal("AssertTotal", fact.Site?.ViaHelper);
    }

    private static AssertionFact OnlyFact(string body, string members = "") => Assert.Single(Single(NUnit(body, members)).Assertions);
}
