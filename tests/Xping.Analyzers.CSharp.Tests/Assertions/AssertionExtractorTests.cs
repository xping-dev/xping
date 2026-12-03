// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Assertions;
using Xping.Core.Facts;
using Xping.Testing;
using static Xping.Analyzers.CSharp.Tests.Assertions.AssertionHarness;

namespace Xping.Analyzers.CSharp.Tests.Assertions;

public sealed class AssertionExtractorTests
{
    [Theory]
    [InlineData("Assert.Frobnicate(1, cart.Total);")]
    [InlineData("Assert.AreEqual(1, cart.Total);")]
    [InlineData("cart.Total.Should().Frobnicate(1);")]
    [InlineData("Should.Frobnicate(() => cart.Pay());")]
    [InlineData("cart.Total.ShouldBe(1, \"a\", \"b\");")]
    public void AnUnknownMemberIsUnrecognizedNeverGuessed(string call)
    {
        ArgumentNullException.ThrowIfNull(call);
        AssertionFact fact = OnlyFact(call);

        Assert.Null(fact.Matcher);
        Assert.Null(fact.Level);
        Assert.Null(fact.Subject);
        Assert.Equal(call.TrimEnd(';'), fact.Text);
    }

    [Theory]
    [InlineData("Assert.Frobnicate(1, cart.Total);")]
    [InlineData("ClassicAssert.Frobnicate(1, cart.Total);")]
    [InlineData("CollectionAssert.Frobnicate(cart.Items);")]
    [InlineData("StringAssert.Frobnicate(\"a\", cart.Name);")]
    [InlineData("FileAssert.Frobnicate(cart.File);")]
    [InlineData("DirectoryAssert.Frobnicate(cart.Folder);")]
    [InlineData("Assume.Frobnicate(cart.Total);")]
    [InlineData("Assert.IsInstanceOfType(cart, typeof(Cart));")]
    public void AnUnknownNUnitMemberIsUnrecognizedNeverGuessed(string call)
    {
        ArgumentNullException.ThrowIfNull(call);
        AssertionFact fact = Assert.Single(Single(NUnit(call)).Assertions);

        Assert.Null(fact.Matcher);
        Assert.Null(fact.Level);
        Assert.Equal(call.TrimEnd(';'), fact.Text);
    }

    [Theory]
    [InlineData("Assert.Frobnicate(1, cart.Total);")]
    [InlineData("CollectionAssert.Frobnicate(cart.Items);")]
    [InlineData("StringAssert.Frobnicate(cart.Name, \"a\");")]
    [InlineData("Assert.Zero(cart.Total);")]
    public void AnUnknownMSTestMemberIsUnrecognizedNeverGuessed(string call)
    {
        ArgumentNullException.ThrowIfNull(call);
        AssertionFact fact = Assert.Single(Single(MSTest(call)).Assertions);

        Assert.Null(fact.Matcher);
        Assert.Null(fact.Level);
    }

    [Theory]
    [InlineData("order.ShouldBeValid();", "ShouldBeValid")]
    [InlineData("order.ShouldHaveShipped(2);", "ShouldHaveShipped")]
    public void AnUnknownShouldlyMemberIsAHelperCall(string call, string helper)
    {
        ExtractedAssertions extracted = Single(XUnit(call, usings: "using Shouldly;"));

        Assert.Empty(extracted.Assertions);
        Assert.Equal(helper, Assert.Single(extracted.HelperCalls).Name);
    }

    [Fact]
    public void AndKeepsTheChainSubjectAndOtherLinksDropIt()
    {
        IReadOnlyList<AssertionFact> facts = Single(XUnit(
            "act.Should().Throw<InvalidOperationException>().WithMessage(\"paid\").And.Message.Should();"
            + "cart.Total.Should().BeGreaterThan(1).And.BeLessThan(10);")).Assertions;

        Assert.Equal(
            ["fluentassertions:Should().Throw", "fluentassertions:Should().WithMessage", "fluentassertions:Should().BeGreaterThan", "fluentassertions:Should().BeLessThan"],
            facts.Select(f => f.Matcher));
        Assert.Equal("act", facts[0].Subject?.Root);
        Assert.Null(facts[1].Subject);
        Assert.Equal("\"paid\"", facts[1].Expected?.Fingerprint);
        Assert.Equal("cart.Total", facts[2].Subject?.Root);
        Assert.Equal("cart.Total", facts[3].Subject?.Root);
        Assert.Equal("cart.Total.Should().BeGreaterThan(1).And.BeLessThan(10)", facts[3].Text);
        Assert.Equal("cart.Total.Should().BeGreaterThan(1)", facts[2].Text);
    }

    [Fact]
    public void AReceiverHoldingAChainGivesNoSubject()
    {
        IReadOnlyList<AssertionFact> facts = Single(XUnit("cart.Items.Should().ContainSingle().Which.Name.Should().Be(\"a\");")).Assertions;

        Assert.Equal(2, facts.Count);
        AssertionFact single = Assert.Single(facts, f => f.Matcher == "fluentassertions:Should().ContainSingle");
        AssertionFact name = Assert.Single(facts, f => f.Matcher == "fluentassertions:Should().Be");
        Assert.Equal(new AssertionSubject { Root = "cart.Items", Aspect = SubjectAspect.Count }, single.Subject);
        Assert.Null(name.Subject);
        Assert.Equal(AssertionLevel.Exact, name.Level);
        Assert.Equal("\"a\"", name.Expected?.Fingerprint);
    }

    [Theory]
    [InlineData("var dto = result.Should().BeOfType<OkObjectResult>().Which.Value.As<OrderDto>();", "fluentassertions:Should().BeOfType")]
    [InlineData("var name = cart.Items.Should().ContainSingle().Which.Name.ToUpperInvariant();", "fluentassertions:Should().ContainSingle")]
    [InlineData("var code = rule.Should().BeAssignableTo<IRule>().Subject.Code.Trim();", "fluentassertions:Should().BeAssignableTo")]
    public void ACallPastWhichIsNotALink(string body, string matcher)
    {
        AssertionFact fact = Assert.Single(Single(XUnit(body)).Assertions);

        Assert.Equal(matcher, fact.Matcher);
    }

    [Fact]
    public void AnUnknownLinkEndsTheChain()
    {
        IReadOnlyList<AssertionFact> facts = Single(XUnit("cart.Total.Should().Be(3).And.Frobnicate().And.Be(4);")).Assertions;

        Assert.Equal(2, facts.Count);
        Assert.Equal("fluentassertions:Should().Be", facts[0].Matcher);
        Assert.Null(facts[1].Matcher);
        Assert.Equal("cart.Total.Should().Be(3).And.Frobnicate()", facts[1].Text);
    }

    [Theory]
    [InlineData("sut.Invoking(s => s.Pay(cart)).Should().Throw<ArgumentException>();", "sut.Pay(cart)")]
    [InlineData("_sut.Awaiting(s => s.PayAsync(cart)).Should().ThrowAsync<ArgumentException>();", "_sut.PayAsync(cart)")]
    [InlineData("sut.Awaiting(async s => await s.PayAsync(s.Cart)).Should().NotThrowAsync();", "sut.PayAsync(sut.Cart)")]
    [InlineData("FluentActions.Invoking(() => sut.Pay(cart)).Should().Throw<ArgumentException>();", "sut.Pay(cart)")]
    [InlineData("point.Invoking(x => x.Move(x: -1)).Should().Throw<ArgumentException>();", "point.Move(x:-1)")]
    [InlineData("sut.Invoking(s => s.Create(new { s = 1 })).Should().Throw<ArgumentException>();", "sut.Create(new{s=1})")]
    [InlineData("sut.Invoking(s => s.Create<s>(s)).Should().Throw<ArgumentException>();", "sut.Create<s>(sut)")]
    [InlineData("Action act = () => sut.Pay(cart); act.Should().Throw<ArgumentException>();", "sut.Pay(cart)")]
    [InlineData("Should.Throw<ArgumentException>(() => sut.Pay(cart));", "sut.Pay(cart)")]
    [InlineData("Action act = () => sut.Pay(cart); act.ShouldThrow<ArgumentException>();", "sut.Pay(cart)")]
    public void FluentThrowsReadTheCodeThatShouldThrow(string body, string root)
    {
        AssertionFact fact = Assert.Single(Single(XUnit(body, usings: "using FluentAssertions;\nusing Shouldly;")).Assertions);

        Assert.Equal(new AssertionSubject { Root = root, Aspect = SubjectAspect.Throws }, fact.Subject);
    }

    [Theory]
    [InlineData("cart.Items.Should().AllSatisfy(i => i.Price.Should().BePositive());", true)]
    [InlineData("cart.Items.Should().Satisfy<Cart>(c => c.Total.Should().BePositive());", false)]
    [InlineData("cart.ShouldSatisfyAllConditions(() => cart.Total.ShouldBePositive());", false)]
    [InlineData("cart.ShouldSatisfyAllConditions(\"cart totals\", () => cart.Total.ShouldBePositive());", false)]
    public void FluentContainersHoldTheirInspectorsAssertions(string body, bool inLoop)
    {
        AssertionFact fact = Assert.Single(Single(XUnit(body)).Assertions);

        Assert.Equal(inLoop, fact.Site?.InLoop ?? false);
        Assert.Contains("BePositive", fact.Matcher, StringComparison.Ordinal);
    }

    [Fact]
    public void SatisfyRespectivelyCountsItsInspectors()
    {
        IReadOnlyList<AssertionFact> facts = Single(XUnit(
            "cart.Items.Should().SatisfyRespectively(a => a.Sku.Should().Be(\"A\"), b => b.Sku.Should().Be(\"B\"));")).Assertions;

        AssertionFact count = Assert.Single(facts, f => f.Matcher == "fluentassertions:Should().SatisfyRespectively");
        Assert.Equal(new AssertionSubject { Root = "cart.Items", Aspect = SubjectAspect.Count }, count.Subject);
        Assert.Equal("2", count.Expected?.Fingerprint);
        Assert.Equal(3, facts.Count);
    }

    [Theory]
    [InlineData("catch (XunitException) { }", true)]
    [InlineData("catch (AssertionFailedException) { }", true)]
    [InlineData("catch (ShouldAssertException) { }", false)]
    public void FluentAssertionsThrowThroughTheTestFramework(string clause, bool swallowed)
    {
        AssertionFact fact = OnlyFact($"try {{ cart.Total.Should().Be(3); }} {clause}");

        Assert.Equal(swallowed, fact.Site?.Swallowed ?? false);
    }

    [Theory]
    [InlineData("catch (ShouldAssertException) { }", true)]
    [InlineData("catch (XunitException) { }", false)]
    public void ShouldlyThrowsItsOwnException(string clause, bool swallowed)
    {
        AssertionFact fact = OnlyFact($"try {{ cart.Total.ShouldBe(3); }} {clause}");

        Assert.Equal(swallowed, fact.Site?.Swallowed ?? false);
    }

    [Theory]
    [InlineData("cart.Items.Should().HaveCountGreaterThan(0);")]
    [InlineData("cart.Items.Should().HaveCountGreaterThanOrEqualTo(1);")]
    [InlineData("cart.Items.Should().NotBeEmpty();")]
    [InlineData("cart.Items.ShouldNotBeEmpty();")]
    [InlineData("cart.Items.Count.ShouldBeGreaterThan(0);")]
    [InlineData("cart.Items.Count.Should().BePositive();")]
    public void FluentNotEmptySpellingsAgree(string call)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(AssertionLevel.Shape, fact.Level);
        Assert.Equal(new AssertionSubject { Root = "cart.Items", Aspect = SubjectAspect.Count }, fact.Subject);
        Assert.Empty(fact.Parameters);
    }

    [Theory]
    [InlineData("false.Should().BeTrue();")]
    [InlineData("true.ShouldBeFalse();")]
    public void AFluentLiteralFailingConditionIsFail(string call)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(AssertionLevel.Exact, fact.Level);
        Assert.Null(fact.Subject);
    }

    [Theory]
    [InlineData("cart.Should().BeEquivalentTo(expected, o => o.Excluding(c => c.Id));", "fluentassertions:Should().BeEquivalentTo(excluding)", "bounded")]
    [InlineData("cart.Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());", "fluentassertions:Should().BeEquivalentTo(options)", "exact")]
    [InlineData("cart.Should().BeEquivalentTo(expected, \"same cart\");", "fluentassertions:Should().BeEquivalentTo", "exact")]
    [InlineData("rate.Should().BeCloseTo(1.08, 0.01);", "fluentassertions:Should().BeCloseTo", "bounded")]
    [InlineData("paidAt.Should().BeCloseTo(now, TimeSpan.FromSeconds(1));", "fluentassertions:Should().BeCloseTo(timeSpan)", "bounded")]
    [InlineData("rate.ShouldBe(1.08, 0.01);", "shouldly:ShouldBe(tolerance)", "bounded")]
    [InlineData("rate.ShouldBe(1.08, \"rate\");", "shouldly:ShouldBe", "exact")]
    [InlineData("items.ShouldBe(expected, ignoreOrder: true);", "shouldly:ShouldBe(ignoreOrder)", "exact")]
    [InlineData("cart.Items.Should().BeInAscendingOrder();", "fluentassertions:Should().BeInAscendingOrder", "bounded")]
    [InlineData("cart.Items.Should().BeInAscendingOrder(\"lines are sorted\");", "fluentassertions:Should().BeInAscendingOrder(because)", "bounded")]
    [InlineData("cart.Items.Should().BeInDescendingOrder(\"newest first\", 1);", "fluentassertions:Should().BeInDescendingOrder(because)", "bounded")]
    [InlineData("cart.Items.Should().OnlyHaveUniqueItems(\"no duplicates\");", "fluentassertions:Should().OnlyHaveUniqueItems(because)", "bounded")]
    [InlineData("cart.Items.Should().OnlyHaveUniqueItems(i => i.Sku, \"no duplicates\");", "fluentassertions:Should().OnlyHaveUniqueItems", "bounded")]
    [InlineData("cart.Items.ShouldBeInOrder(\"sorted\");", "shouldly:ShouldBeInOrder(customMessage)", "bounded")]
    [InlineData("cart.Items.ShouldBeInOrder(SortDirection.Descending, \"sorted\");", "shouldly:ShouldBeInOrder", "bounded")]
    public void FluentOverloadsAreToldApartByArgumentClass(string call, string matcher, string level)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(matcher, fact.Matcher);
        Assert.Equal(Level(level), fact.Level);
    }

    [Fact]
    public void TwoMatchingRowsMakeACallUnrecognized()
    {
        AssertionFact fact = OnlyFact("Assert.Equal(1.0825, rate, digits);");

        Assert.Null(fact.Matcher);
        Assert.Null(fact.Level);
    }

    [Theory]
    [InlineData("Assert.AreEqual(1.08, rate, 0.01);", "mstest:Assert.AreEqual(tolerance)", "bounded")]
    [InlineData("Assert.AreEqual(100L, count, 5L);", "mstest:Assert.AreEqual(tolerance)", "bounded")]
    [InlineData("Assert.AreEqual(1.0825, rate, epsilon);", "mstest:Assert.AreEqual(tolerance)", "bounded")]
    [InlineData("Assert.AreEqual(expected, cart, new CartComparer());", "mstest:Assert.AreEqual(comparer)", "exact")]
    [InlineData("Assert.AreEqual(\"a\", name, \"names differ\");", "mstest:Assert.AreEqual", "exact")]
    [InlineData("Assert.AreEqual(\"a\", name, true);", "mstest:Assert.AreEqual(ignoreCase)", "bounded")]
    [InlineData("Assert.AreEqual(\"a\", name, false);", "mstest:Assert.AreEqual(caseSensitive)", "exact")]
    [InlineData("Assert.AreEqual(\"a\", name, true, CultureInfo.InvariantCulture);", "mstest:Assert.AreEqual(ignoreCaseCulture)", "bounded")]
    public void MSTestOverloadsAreToldApartByArgumentClass(string call, string matcher, string level)
    {
        AssertionFact fact = Assert.Single(Single(MSTest(call)).Assertions);

        Assert.Equal(matcher, fact.Matcher);
        Assert.Equal(Level(level), fact.Level);
    }

    [Theory]
    [InlineData("[ExpectedException(typeof(InvalidOperationException))]", "exact", "InvalidOperationException")]
    [InlineData("[ExpectedException(typeof(InvalidOperationException), \"no throw\")]", "exact", "InvalidOperationException")]
    [InlineData("[ExpectedException(typeof(ArgumentException), AllowDerivedTypes = true)]", "exact", "ArgumentException")]
    [InlineData("[ExpectedExceptionAttribute(typeof(Exception))]", "shape", "Exception")]
    [InlineData("[ExpectedException(typeof(System.Exception))]", "shape", "System . Exception")]
    public void ExpectedExceptionIsAThrowsAssertionWithoutASubject(string attribute, string level, string type)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        AssertionFact fact = Assert.Single(Single(MSTest("sut.Pay(cart);", attribute)).Assertions);

        Assert.Equal("mstest:ExpectedException", fact.Matcher);
        Assert.Equal(Level(level), fact.Level);
        Assert.Null(fact.Subject);
        Assert.Equal(type, fact.Expected?.Fingerprint);
        Assert.Equal(attribute.Trim('[', ']'), fact.Text);
        Assert.Null(fact.Site);
    }

    [Fact]
    public void ExpectedExceptionIsReadOnlyInAnMSTestTest()
    {
        string nunit = """
            using NUnit.Framework;

            public class CartTests
            {
                [Test]
                [ExpectedException(typeof(InvalidOperationException))]
                public void Pays() => sut.Pay(cart);
            }
            """;

        Assert.Empty(Single(nunit).Assertions);
        Assert.Null(Assert.Single(Single(MSTest("sut.Pay(cart);", "[ExpectedException(\"InvalidOperationException\")]")).Assertions).Matcher);
    }

    [Theory]
    [InlineData("Assert.Pass();")]
    [InlineData("Assert.Ignore(\"later\");")]
    [InlineData("Assert.Inconclusive(\"later\");")]
    [InlineData("Assert.Warn(\"soft\");")]
    [InlineData("Assume.That(cart.IsOpen, Is.True);")]
    [InlineData("Assume.That(cart.IsOpen);")]
    [InlineData("using (Assert.EnterMultipleScope()) { }")]
    public void NUnitSkipsAndWarningsAreNotAssertions(string body) =>
        Assert.Empty(Single(NUnit(body)).Assertions);

    [Fact]
    public void NUnitMultipleIsAContainer()
    {
        ExtractedAssertions extracted = Single(NUnit(
            "Assert.Multiple(() => { Assert.AreEqual(3, cart.Count); ClassicAssert.IsNotNull(cart.Owner); });"));

        Assert.Equal(["nunit:Assert.AreEqual", "nunit:ClassicAssert.IsNotNull"], extracted.Assertions.Select(a => a.Matcher));
        Assert.Contains("nunit:Assert.Multiple", extracted.UsedMatchers);
    }

    [Theory]
    [InlineData("catch (AssertionException) { }", true)]
    [InlineData("catch (ResultStateException) { }", true)]
    [InlineData("catch (AssertFailedException) { }", false)]
    public void NUnitAssertionExceptionsSwallow(string clause, bool swallowed)
    {
        AssertionFact fact = Assert.Single(Single(NUnit($"try {{ Assert.That(cart.Total, Is.EqualTo(3)); }} {clause}")).Assertions);

        Assert.Equal(swallowed, fact.Site?.Swallowed ?? false);
    }

    [Theory]
    [InlineData("catch (AssertFailedException) { }", true)]
    [InlineData("catch (UnitTestAssertException) { }", true)]
    [InlineData("catch (AssertionException) { }", false)]
    public void MSTestAssertionExceptionsSwallow(string clause, bool swallowed)
    {
        AssertionFact fact = Assert.Single(Single(MSTest($"try {{ Assert.AreEqual(3, cart.Total); }} {clause}")).Assertions);

        Assert.Equal(swallowed, fact.Site?.Swallowed ?? false);
    }

    [Theory]
    [InlineData("Assert.Positive(cart.Total);", "nunit")]
    [InlineData("Assert.That(cart.Total, Is.Positive);", "nunit")]
    [InlineData("Assert.IsPositive(cart.Total);", "mstest")]
    public void PositiveImpliesAStrictLowerBoundOfZero(string call, string framework)
    {
        ArgumentNullException.ThrowIfNull(call);
        string source = framework == "nunit" ? NUnit(call) : MSTest(call);
        AssertionFact fact = Assert.Single(Single(source).Assertions);

        Assert.Equal(AssertionLevel.Bounded, fact.Level);
        Assert.Equal([new NumericParameter { Role = ParameterRole.LowerBound, Value = 0 }], fact.Parameters);

        // On a count, "more than zero" is not empty (§7.2 rule 3).
        string count = call.Replace("cart.Total", "cart.Items.Count", StringComparison.Ordinal);
        AssertionFact notEmpty = Assert.Single(Single(framework == "nunit" ? NUnit(count) : MSTest(count)).Assertions);
        Assert.Equal(AssertionLevel.Shape, notEmpty.Level);
        Assert.Empty(notEmpty.Parameters);
    }

    [Fact]
    public void MSTestThatReadsTheLambdaAsACondition()
    {
        AssertionFact fact = Assert.Single(Single(MSTest("Assert.That(() => cart.Total > 5);")).Assertions);

        Assert.Equal("mstest:Assert.That", fact.Matcher);
        Assert.Equal(AssertionLevel.Bounded, fact.Level);
        Assert.Equal("cart.Total", fact.Subject?.Root);
    }

    [Fact]
    public void LibrariesApplyOnlyWhenInPlay()
    {
        ExtractedAssertions nunitCall = Single(XUnit("Assert.AreEqual(3, cart.Count);"));
        Assert.Null(Assert.Single(nunitCall.Assertions).Matcher);

        ExtractedAssertions moqWithoutUsing = Single(XUnit("signature.Verify(data);"));
        Assert.Empty(moqWithoutUsing.Assertions);
        Assert.Equal("Verify", Assert.Single(moqWithoutUsing.HelperCalls).Name);

        // Outside an xUnit test the xUnit rows are not in play: the class isn't xUnit's Assert.
        ExtractedAssertions nunit = Single("""
            using NUnit.Framework;

            public class CartTests
            {
                [Test]
                public void Checks() => Assert.Equal(3, cart.Count);
            }
            """);
        Assert.DoesNotContain(nunit.Assertions, a => a.Matcher?.StartsWith("xunit:", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData("Assert.Throws<InvalidOperationException>(() => cart.Pay());", "exact", "InvalidOperationException")]
    [InlineData("Assert.ThrowsAny<ArgumentException>(() => cart.Pay());", "exact", "ArgumentException")]
    [InlineData("Assert.ThrowsAny<Exception>(() => cart.Pay());", "shape", "Exception")]
    [InlineData("Assert.Throws<System.Exception>(() => cart.Pay());", "shape", "System . Exception")]
    [InlineData("Assert.Throws<global::System.Exception>(() => cart.Pay());", "shape", "global :: System . Exception")]
    [InlineData("Assert.Throws(typeof(Exception), () => cart.Pay());", "shape", "Exception")]
    public void ThrowOfExceptionIsShapeAndOfASpecificTypeIsExact(string call, string level, string type)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(Level(level), fact.Level);
        Assert.Equal(new AssertionSubject { Root = "cart.Pay()", Aspect = SubjectAspect.Throws }, fact.Subject);
        Assert.Equal(type, fact.Expected?.Fingerprint);
    }

    [Theory]
    [InlineData("Assert.NotEqual(0m, cart.Total);")]
    [InlineData("Assert.NotSame(Carts.First, cart);")]
    [InlineData("Assert.NotNull(cart.Owner);")]
    [InlineData("Assert.DoesNotContain(\"GST\", cart.Taxes);")]
    [InlineData("Assert.DoesNotMatch(\"^TMP\", cart.Reference);")]
    [InlineData("Assert.NotInRange(cart.Total, 0m, 1m);")]
    [InlineData("Assert.IsNotType<DraftCart>(cart);")]
    [InlineData("Assert.True(cart.Total != 0m);")]
    [InlineData("Assert.False(cart.Total == 0m);")]
    [InlineData("Assert.True(cart is not DraftCart);")]
    public void NegativeChecksAreShape(string call)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(AssertionLevel.Shape, fact.Level);
        Assert.Empty(fact.Parameters);
    }

    [Theory]
    [InlineData("Assert.NotEmpty(cart.Items);")]
    [InlineData("Assert.True(cart.Items.Count > 0);")]
    [InlineData("Assert.True(cart.Items.Count >= 1);")]
    [InlineData("Assert.True(cart.Items.Count() != 0);")]
    [InlineData("Assert.True(cart.Items.Any());")]
    [InlineData("Assert.False(cart.Items.Length == 0);")]
    public void NotEmptySpellingsAgree(string call)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(AssertionLevel.Shape, fact.Level);
        Assert.Equal(new AssertionSubject { Root = "cart.Items", Aspect = SubjectAspect.Count }, fact.Subject);
        Assert.Empty(fact.Parameters);
        Assert.Null(fact.Expected);
    }

    [Theory]
    [InlineData("Assert.True(true);")]
    [InlineData("Assert.Equal(5, 5);")]
    [InlineData("Assert.Null(null);")]
    [InlineData("var limit = 10; Assert.True(limit > 0);")]
    [InlineData("const int limit = 10; Assert.True(limit > 0);")]
    [InlineData("Assert.Equal(cart.Total, cart.Total);")]
    [InlineData("Assert.True(cart.Total == cart.Total);")]
    public void AConstantSubjectIsTrivial(string body) =>
        Assert.Equal(AssertionLevel.Trivial, OnlyFact(body).Level);

    [Fact]
    public void ALocalWrittenAgainIsNotConstant() =>
        Assert.Equal(AssertionLevel.Bounded, OnlyFact("var limit = 10; limit = Next(); Assert.True(limit > 0);").Level);

    [Theory]
    [InlineData("Assert.True(false);", "xunit:Assert.True")]
    [InlineData("Assert.False(true, \"never\");", "xunit:Assert.False")]
    [InlineData("Assert.Fail(\"never\");", "xunit:Assert.Fail")]
    public void AssertTrueFalseIsFail(string call, string matcher)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(matcher, fact.Matcher);
        Assert.Equal(AssertionLevel.Exact, fact.Level);
        Assert.Null(fact.Subject);
        Assert.Null(fact.Expected);
    }

    [Fact]
    public void SwappedArgumentsAreSwappedBack()
    {
        AssertionFact swapped = OnlyFact("Assert.Equal(fee, 42.50m);");
        AssertionFact inOrder = OnlyFact("Assert.Equal(42.50m, fee);");

        Assert.Equal("fee", swapped.Subject?.Root);
        Assert.Equal(new ExpectedValue { Fingerprint = "42.5", Literal = true }, swapped.Expected);
        Assert.Equal(AssertionLevel.Exact, swapped.Level);
        Assert.Equal(inOrder.Subject, swapped.Subject);
        Assert.Equal(inOrder.Expected, swapped.Expected);
    }

    [Theory]
    [InlineData("fee > 5", "bounded", "fee", "lowerBound", 5.0)]
    [InlineData("fee >= 5", "bounded", "fee", "lowerBound", 5.0)]
    [InlineData("fee < 5", "bounded", "fee", "upperBound", 5.0)]
    [InlineData("fee <= 5", "bounded", "fee", "upperBound", 5.0)]
    [InlineData("5 < fee", "bounded", "fee", "lowerBound", 5.0)]
    [InlineData("5 >= fee", "bounded", "fee", "upperBound", 5.0)]
    [InlineData("!(fee < 5)", "bounded", "fee", "lowerBound", 5.0)]
    [InlineData("fee < limit", "bounded", "fee", null, 0.0)]
    [InlineData("fee == 5", "exact", "fee", null, 0.0)]
    [InlineData("5 == fee", "exact", "fee", null, 0.0)]
    [InlineData("fee.Equals(5)", "exact", "fee", null, 0.0)]
    [InlineData("Equals(fee, 5)", "exact", "fee", null, 0.0)]
    [InlineData("object.Equals(fee, 5)", "exact", "fee", null, 0.0)]
    [InlineData("ReferenceEquals(cart, Carts.Last)", "exact", "cart", null, 0.0)]
    [InlineData("cart.Skus.SequenceEqual(Expected)", "exact", "cart.Skus", null, 0.0)]
    [InlineData("cart.Owner == null", "exact", "cart.Owner", null, 0.0)]
    [InlineData("cart.Owner is null", "exact", "cart.Owner", null, 0.0)]
    [InlineData("fee != 5", "shape", "fee", null, 0.0)]
    [InlineData("cart.Owner is not null", "shape", "cart.Owner", null, 0.0)]
    [InlineData("cart is PaidCart", "shape", "cart", null, 0.0)]
    [InlineData("cart.Reference.Contains(\"42\")", "bounded", "cart.Reference", null, 0.0)]
    [InlineData("cart.Reference.StartsWith(\"INV\")", "bounded", "cart.Reference", null, 0.0)]
    [InlineData("cart.Reference.EndsWith(\"42\")", "bounded", "cart.Reference", null, 0.0)]
    [InlineData("Regex.IsMatch(cart.Reference, \"^INV\")", "bounded", "cart.Reference", null, 0.0)]
    [InlineData("cart.Items.All(i => i.Price > 0)", "bounded", "cart.Items", null, 0.0)]
    [InlineData("cart.Items.Any(i => i.Price > 0)", "bounded", "cart.Items", null, 0.0)]
    [InlineData("cart.IsPaid", "exact", "cart.IsPaid", null, 0.0)]
    [InlineData("!cart.IsPaid", "exact", "cart.IsPaid", null, 0.0)]
    [InlineData("fee >= 1 && fee <= 10", "bounded", "fee", "lowerBound", 1.0)]
    [InlineData("fee == 1 || fee == 2", "bounded", "fee", null, 0.0)]
    public void ConditionFormsGiveTheirLevelRootAndBound(string condition, string level, string root, string? role, double value)
    {
        AssertionFact fact = OnlyFact($"Assert.True({condition});");

        Assert.Equal("xunit:Assert.True", fact.Matcher);
        Assert.Equal(Level(level), fact.Level);
        Assert.Equal(root, fact.Subject?.Root);
        if (role is null)
        {
            Assert.Empty(fact.Parameters);
        }
        else
        {
            NumericParameter first = fact.Parameters[0];
            Assert.Equal(role, FactsJsonRole(first.Role));
            Assert.Equal(value, first.Value);
        }
    }

    [Theory]
    [InlineData("Assert.True(invoice is PaidInvoice);")]
    [InlineData("Assert.False(invoice is not PaidInvoice);")]
    [InlineData("Assert.True(!(invoice is not PaidInvoice));")]
    public void NegationPushesThroughATypePattern(string call)
    {
        AssertionFact fact = OnlyFact(call);

        Assert.Equal(AssertionLevel.Shape, fact.Level);
        Assert.Equal("invoice", fact.Subject?.Root);
        Assert.Equal("PaidInvoice", fact.Expected?.Fingerprint);
    }

    [Fact]
    public void AndSplitsByRootAndOrWithTwoRootsHasNoSubject()
    {
        ExtractedAssertions and = Single(XUnit("Assert.True(cart.Total > 0 && cart.Owner == \"ACME\");"));
        Assert.Equal(["cart.Total", "cart.Owner"], and.Assertions.Select(a => a.Subject?.Root));

        AssertionFact or = OnlyFact("Assert.True(cart.IsPaid || cart.IsWaived);");
        Assert.Equal(AssertionLevel.Bounded, or.Level);
        Assert.Null(or.Subject);
    }

    [Theory]
    [InlineData("order.Lines.Count", "order.Lines")]
    [InlineData("order.Skus.Length", "order.Skus")]
    [InlineData("order.Skus.LongLength", "order.Skus")]
    [InlineData("order.Lines.Count()", "order.Lines")]
    [InlineData("order.Lines.LongCount()", "order.Lines")]
    [InlineData("order.Customer?.Orders.Count", "order.Customer?.Orders")]
    [InlineData("order.Customer?.Count", "order.Customer")]
    [InlineData("this.order.Lines.Count", "order.Lines")]
    public void CountMembersFoldIntoTheirCollection(string actual, string root)
    {
        AssertionFact fact = OnlyFact($"Assert.Equal(3, {actual});");

        Assert.Equal(new AssertionSubject { Root = root, Aspect = SubjectAspect.Count }, fact.Subject);
    }

    [Theory]
    [InlineData("order.Lines.Count(line => line.Paid)", "order.Lines.Count(line=>line.Paid)")]
    [InlineData("order.Lines.Total", "order.Lines.Total")]
    public void ACountWithAPredicateIsNotFolded(string actual, string root)
    {
        AssertionFact fact = OnlyFact($"Assert.Equal(3, {actual});");

        Assert.Equal(new AssertionSubject { Root = root, Aspect = SubjectAspect.Value }, fact.Subject);
    }

    [Theory]
    [InlineData("Action act = () => sut.Pay(cart); Assert.Throws<InvalidOperationException>(act);", "sut.Pay(cart)")]
    [InlineData("var act = () => { sut.Pay(cart); }; Assert.Throws<InvalidOperationException>(act);", "sut.Pay(cart)")]
    [InlineData("Func<Task> act = async () => await sut.PayAsync(cart); await Assert.ThrowsAsync<InvalidOperationException>(act);", "sut.PayAsync(cart)")]
    [InlineData("Action act = () => sut.Pay(cart); act = () => sut.Void(); Assert.Throws<InvalidOperationException>(act);", "act")]
    [InlineData("Action inner = () => sut.Pay(cart); Action act = inner; Assert.Throws<InvalidOperationException>(act);", "act")]
    public void ALocalDelegateIsResolvedOneLevel(string body, string root) =>
        Assert.Equal(new AssertionSubject { Root = root, Aspect = SubjectAspect.Throws }, OnlyFact(body).Subject);

    [Fact]
    public void AHelperIsFollowedOncePerCallSiteWithSubstitution()
    {
        ExtractedAssertions extracted = Single(XUnit(
            "AssertPositive(first.Items.Count); AssertPositive(second.Total);",
            "private static void AssertPositive(decimal n) => Assert.True(n > 0);"));

        Assert.Collection(
            extracted.Assertions,
            a =>
            {
                Assert.Equal(new AssertionSubject { Root = "first.Items", Aspect = SubjectAspect.Count }, a.Subject);
                Assert.Equal(AssertionLevel.Shape, a.Level);
                Assert.Equal("AssertPositive", a.Site?.ViaHelper);
            },
            a =>
            {
                Assert.Equal(new AssertionSubject { Root = "second.Total", Aspect = SubjectAspect.Value }, a.Subject);
                Assert.Equal(AssertionLevel.Bounded, a.Level);
                Assert.Equal("AssertPositive", a.Site?.ViaHelper);
            });
        Assert.Empty(extracted.HelperCalls);
    }

    [Fact]
    public void AHelperSubstitutesTheCallersConstantsNotItsOwn()
    {
        AssertionFact fact = OnlyFact(
            "var cart = Carts.Last; AssertTotal(cart, 30.00m);",
            "private static void AssertTotal(Cart cart, decimal total) => Assert.Equal(total, cart.Total);");

        Assert.Equal("cart.Total", fact.Subject?.Root);
        Assert.Equal(new ExpectedValue { Fingerprint = "30", Literal = true }, fact.Expected);
        Assert.Equal(AssertionLevel.Exact, fact.Level);
    }

    [Fact]
    public void ANestedHelperIsAHelperCall()
    {
        ExtractedAssertions extracted = Single(XUnit(
            "AssertSettled(refund);",
            """
            private static void AssertSettled(Refund refund)
            {
                Assert.Equal(RefundState.Settled, refund.State);
                AssertPositive(refund.Amount);
            }

            private static void AssertPositive(decimal n) => Assert.True(n > 0);
            """));

        AssertionFact fact = Assert.Single(extracted.Assertions);
        Assert.Equal("refund.State", fact.Subject?.Root);
        Assert.Equal("AssertPositive", Assert.Single(extracted.HelperCalls).Name);
    }

    [Fact]
    public void ANestedHelperHoldingOnlyAHelperCallIsAHelperCall()
    {
        ExtractedAssertions extracted = Single(XUnit(
            "CheckAll(refund);",
            """
            private static void CheckAll(Refund refund) => CheckRefund(refund);
            private static void CheckRefund(Refund refund) => AssertRefundSettled(refund);
            """));

        Assert.Empty(extracted.Assertions);
        Assert.Equal("CheckRefund", Assert.Single(extracted.HelperCalls).Name);
    }

    [Fact(Timeout = 10_000)]
    public async Task ACliqueOfNonAssertingMethodsIsProbedOncePerMethod()
    {
        // 16 methods that all call one another and never assert: one probe per path would be
        // about 16! walks; one per method finishes at once.
        const int count = 16;
        string methods = string.Join("\n", Enumerable.Range(0, count).Select(i =>
            $"public void M{i}(int n) {{ {string.Concat(Enumerable.Range(0, count).Where(j => j != i).Select(j => $"M{j}(n); "))}}}"));
        string source = $$"""
            using Xunit;

            public class Fake
            {
            {{methods}}
            }

            public class CartTests
            {
                [Fact]
                public void Adds() { var fake = new Fake(); fake.M0(1); Assert.True(true); }
            }
            """;

        IReadOnlyList<(string Name, ExtractedAssertions Extracted)> tests =
            await Task.Run(() => Extract(source), TestContext.Current.CancellationToken);

        Assert.Empty(Assert.Single(tests).Extracted.HelperCalls);
    }

    [Theory]
    [InlineData("A", "B")]
    [InlineData("B", "A")]
    public void MutuallyRecursiveHelpersHoldAnAssertionWhicheverIsAskedFirst(string first, string second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        IReadOnlyList<(string Name, ExtractedAssertions Extracted)> tests = Extract($$"""
            using Xunit;

            public class CartTests
            {
                [Fact]
                public void First() => RunFirst();

                [Fact]
                public void Second() => RunSecond();

                private static void RunFirst() => {{first}}(1);
                private static void RunSecond() => {{second}}(2);

                private static void A(int n)
                {
                    if (n > 0)
                        B(n - 1);
                    Assert.True(n >= 0);
                }

                private static void B(int n) => A(n);
            }
            """);

        Assert.Equal(2, tests.Count);
        Assert.Equal(first, Assert.Single(tests[0].Extracted.HelperCalls).Name);
        Assert.Equal(second, Assert.Single(tests[1].Extracted.HelperCalls).Name);
    }

    [Fact]
    public void ASameFileExtensionDoesNotCaptureTheLibraryEntryPoint()
    {
        ExtractedAssertions extracted = Single("""
            using Xunit;

            public class CartTests
            {
                [Fact]
                public void Checks() => Assert.Contains(item, basket.Items);
            }

            public static class BasketExtensions
            {
                public static void Contains(this Basket basket, Item item, Item other) => Assert.Equal(item, other);
            }
            """);

        AssertionFact fact = Assert.Single(extracted.Assertions);
        Assert.Equal("xunit:Assert.Contains", fact.Matcher);
        Assert.Equal(AssertionLevel.Bounded, fact.Level);
        Assert.Null(fact.Site?.ViaHelper);
        Assert.Empty(extracted.HelperCalls);
    }

    [Fact]
    public void OverloadedHelpersAreAHelperCall()
    {
        ExtractedAssertions extracted = Single(XUnit(
            "AssertSettled(refund);",
            """
            private static void AssertSettled(Refund refund) => Assert.Equal(RefundState.Settled, refund.State);
            private static void AssertSettled(Invoice invoice) => Assert.Equal(0m, invoice.Balance);
            """));

        Assert.Empty(extracted.Assertions);
        Assert.Equal("AssertSettled", Assert.Single(extracted.HelperCalls).Name);
    }

    [Theory]
    [InlineData("AssertRefund(refund);", "AssertRefund")]
    [InlineData("await VerifyAsync(refund);", "VerifyAsync")]
    [InlineData("refund.ShouldBeValid();", "ShouldBeValid")]
    [InlineData("ExpectSettled(refund);", "ExpectSettled")]
    [InlineData("CheckState(refund);", "CheckState")]
    [InlineData("Ensure_Settled(refund);", "Ensure_Settled")]
    [InlineData("Assert2(refund);", "Assert2")]
    [InlineData("AssertMatches<Refund>(refund);", "AssertMatches")]
    [InlineData("Checkout(refund);", null)]
    [InlineData("Validate(refund);", null)]
    [InlineData("Assertive(refund);", null)]
    [InlineData("Expected(refund);", null)]
    [InlineData("refund.Should();", null)]
    public void HelperWordsNeedAWordBoundary(string call, string? helper)
    {
        ExtractedAssertions extracted = Single(XUnit(call));

        Assert.Empty(extracted.Assertions);
        if (helper is null)
            Assert.Empty(extracted.HelperCalls);
        else
            Assert.Equal(helper, Assert.Single(extracted.HelperCalls).Name);
    }

    [Theory]
    [InlineData("catch { }")]
    [InlineData("catch (Exception) { }")]
    [InlineData("catch (System.Exception e) { Log(e); }")]
    [InlineData("catch (XunitException) { }")]
    [InlineData("catch (InvalidOperationException) { } catch { }")]
    public void ACatchAllSwallows(string clauses)
    {
        AssertionFact fact = OnlyFact($"try {{ Assert.True(cart.IsPaid); }} {clauses}");

        Assert.True(fact.Site?.Swallowed, Show(fact));
    }

    [Theory]
    [InlineData("catch (Exception e) when (e.Message.Length > 0) { }")]
    [InlineData("catch { throw; }")]
    [InlineData("catch (Exception e) { throw new InvalidOperationException(\"x\", e); }")]
    [InlineData("catch (Exception e) { _ = e ?? throw new InvalidOperationException(); }")]
    [InlineData("catch (InvalidOperationException) { }")]
    [InlineData("finally { }")]
    [InlineData("catch { AssertCleanedUp(); }")]
    public void AFilterOrRethrowDoesNotSwallow(string clauses)
    {
        AssertionFact fact = Assert.Single(
            Single(XUnit($"try {{ Assert.True(cart.IsPaid); }} {clauses}")).Assertions,
            a => a.Matcher == "xunit:Assert.True");

        Assert.False(fact.Site?.Swallowed ?? false, Show(fact));
    }

    [Fact]
    public void AnAssertionInTheCatchDoesNotSwallow()
    {
        ExtractedAssertions extracted = Single(XUnit(
            "try { Assert.True(cart.IsPaid); } catch (Exception) { Assert.Fail(\"not paid\"); }"));

        Assert.All(extracted.Assertions, a => Assert.False(a.Site?.Swallowed ?? false, Show(a)));
        Assert.Equal(2, extracted.Assertions.Count);

        ExtractedAssertions outer = Single(XUnit(
            "try { try { sut.Pay(); } catch (Exception) { Assert.Fail(\"x\"); } } catch { }"));
        Assert.True(Assert.Single(outer.Assertions).Site?.Swallowed);
    }

    [Fact]
    public void UsingStaticAndAliasesReachTheEntryPoint()
    {
        string source = """
            using Xunit;
            using static Xunit.Assert;
            using XAssert = Xunit.Assert;

            public class CartTests
            {
                [Fact]
                public void Checks()
                {
                    Equal(3, cart.Count);
                    XAssert.Equal(3, cart.Count);
                    Xunit.Assert.Equal(3, cart.Count);
                    global::Xunit.Assert.Equal(3, cart.Count);
                }
            }
            """;

        ExtractedAssertions extracted = Single(source);

        Assert.Equal(4, extracted.Assertions.Count);
        Assert.All(extracted.Assertions, a =>
        {
            Assert.Equal("xunit:Assert.Equal", a.Matcher);
            Assert.Equal(new AssertionSubject { Root = "cart", Aspect = SubjectAspect.Count }, a.Subject);
        });
    }

    [Fact]
    public void TwoStaticImportsWithTheSameMemberAreUnrecognized()
    {
        string source = """
            using Xunit;
            using static Xunit.Assert;
            using static Acme.Testing.Assert;

            public class CartTests
            {
                [Fact]
                public void Checks() => Equal(3, cart.Count);
            }
            """;

        Assert.Null(Assert.Single(Single(source).Assertions).Matcher);
    }

    [Fact]
    public void TheSameTextGivesTheSameFacts()
    {
        string source = File.ReadAllText(RepositoryPaths.Combine("samples", "assertions", "xunit", "old.cs"));

        string first = AssertionHarness.Json(Extract(source)).ToJsonString();
        string second = AssertionHarness.Json(Extract(source)).ToJsonString();

        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData("gateway.Verify(g => g.Send(), Times.Frobnicate());")]
    [InlineData("gateway.Verify(g => g.Send(), times);")]
    [InlineData("gateway.VerifyAll(g => g.Send());")]
    [InlineData("gateway.Received(1, 2).Send();")]
    [InlineData("gateway.Received(1)[0] = 3;")]
    [InlineData("A.CallTo(() => gateway.Send()).MustHaveHappenedSometimes();")]
    public void AnUnknownVerificationIsUnrecognizedNeverGuessed(string call)
    {
        ArgumentNullException.ThrowIfNull(call);
        AssertionFact fact = OnlyMockFact(call);

        Assert.Null(fact.Matcher);
        Assert.Null(fact.Level);
        Assert.Null(fact.Subject);
    }

    [Theory]
    [InlineData("gateway.Verify(g => g.Send(It.IsAny<int>()));", "moq:Verify")]
    [InlineData("gateway.Verify(g => g.Send(It.IsAny<int>()), Times.AtLeastOnce());", "moq:Verify(Times.AtLeastOnce)")]
    [InlineData("gateway.Verify(g => g.Send(It.IsAny<int>()), Times.AtLeast(1));", "moq:Verify(Times.AtLeast)")]
    [InlineData("gateway.Received().Send(Arg.Any<int>());", "nsubstitute:Received")]
    [InlineData("A.CallTo(() => gateway.Send(A<int>._)).MustHaveHappened();", "fakeiteasy:MustHaveHappened")]
    [InlineData("A.CallTo(() => gateway.Send(A<int>._)).MustHaveHappened(1, Times.OrMore);", "fakeiteasy:MustHaveHappened(Times.OrMore)")]
    public void AtLeastOneCallIsShape(string call, string matcher)
    {
        AssertionFact fact = OnlyMockFact(call);

        Assert.Equal(matcher, fact.Matcher);
        Assert.Equal(AssertionLevel.Shape, fact.Level);
        Assert.Equal(new AssertionSubject { Root = "gateway.Send", Aspect = SubjectAspect.Calls }, fact.Subject);
        NumericParameter count = Assert.Single(fact.Parameters);
        Assert.Equal((ParameterRole.MinCount, 1.0), (count.Role, count.Value));
    }

    [Theory]
    [InlineData("gateway.Verify(g => g.Inner.Send(1), Times.Once());", "gateway.Inner.Send")]
    [InlineData("_fixture.Gateway.Verify(g => g.Send(1), Times.Once());", "_fixture.Gateway.Send")]
    [InlineData("this.gateway.VerifySet(g => g.Name = It.IsAny<string>(), Times.Once());", "gateway.Name")]
    [InlineData("gateway.VerifyNoOtherCalls();", "gateway")]
    [InlineData("gateway.Received(1).Inner.Send(1);", "gateway.Inner")]
    [InlineData("A.CallTo(() => this.gateway.Inner.Send(1)).MustHaveHappenedOnceExactly();", "gateway.Inner.Send")]
    [InlineData("A.CallTo(gateway).WithAnyArguments().MustNotHaveHappened();", "gateway")]
    public void AVerifiedCallIsRootedAtTheMock(string call, string root) =>
        Assert.Equal(new AssertionSubject { Root = root, Aspect = SubjectAspect.Calls }, OnlyMockFact(call).Subject);

    [Theory]
    [InlineData("Times.Between(1, 5, Moq.Range.Inclusive)", 1.0, 5.0)]
    [InlineData("Times.Between(1, 5, Range.Exclusive)", 2.0, 4.0)]
    [InlineData("Times.Between(1, 5, kind)", null, null)]
    public void AnExclusiveRangeMovesEachBoundByOne(string times, double? min, double? max)
    {
        AssertionFact fact = OnlyMockFact($"gateway.Verify(g => g.Send(), {times});");

        Assert.Equal("moq:Verify(Times.Between)", fact.Matcher);
        Assert.Equal(AssertionLevel.Bounded, fact.Level);
        Assert.Equal(min, fact.Parameters.SingleOrDefault(p => p.Role == ParameterRole.MinCount)?.Value);
        Assert.Equal(max, fact.Parameters.SingleOrDefault(p => p.Role == ParameterRole.MaxCount)?.Value);
    }

    [Theory]
    [InlineData("var mailer = Mock.Of<IMailer>(m => m.Ready);")]
    [InlineData("var mock = Mock.Get(mailer);")]
    [InlineData("A.CallTo(() => gateway.Send(1)).Returns(true);")]
    [InlineData("var gateway = Substitute.For<IGateway>(); gateway.Send(1).Returns(true);")]
    public void MockSetupIsNotAnAssertion(string body)
    {
        ExtractedAssertions extracted = Single(MockTest(body));

        Assert.Empty(extracted.Assertions);
        Assert.Empty(extracted.HelperCalls);
    }

    [Fact]
    public void AVerificationOwnsTheCallsItDescribes()
    {
        ExtractedAssertions moq = Single(MockTest("gateway.Verify(g => g.VerifyPayment(It.IsAny<int>()));"));
        ExtractedAssertions inOrder = Single(MockTest("Received.InOrder(() => { gateway.Connect(); gateway.AssertConnected(); });"));
        ExtractedAssertions received = Single(MockTest("gateway.Received().VerifyPayment(1);"));

        Assert.Equal("gateway.VerifyPayment", Assert.Single(moq.Assertions).Subject?.Root);
        Assert.Equal("nsubstitute:Received.InOrder", Assert.Single(inOrder.Assertions).Matcher);
        Assert.Equal("gateway.VerifyPayment", Assert.Single(received.Assertions).Subject?.Root);
        Assert.Empty(moq.HelperCalls.Concat(inOrder.HelperCalls).Concat(received.HelperCalls));
    }

    [Fact]
    public void ThenIsAnOrderingAssertionAndItsArgumentIsReadToo()
    {
        AssertionFact[] facts = [.. Single(MockTest(
            "A.CallTo(() => gateway.Connect()).MustHaveHappened().Then(A.CallTo(() => gateway.Send(1)).MustHaveHappened());")).Assertions];

        Assert.Equal(["fakeiteasy:MustHaveHappened", "fakeiteasy:Then", "fakeiteasy:MustHaveHappened"], facts.Select(f => f.Matcher));
        Assert.Null(facts[1].Subject);
        Assert.Equal(AssertionLevel.Exact, facts[1].Level);
    }

    [Fact]
    public void MoqAndNSubstituteNeedTheirUsing()
    {
        ExtractedAssertions moq = Single(XUnit("gateway.Verify(g => g.Send(), Times.Once());"));
        ExtractedAssertions nsubstitute = Single(XUnit("gateway.Received(1).Send();"));
        ExtractedAssertions subNamespace = Single(XUnit("gateway.Verify(g => g.Send(), Times.Once());", usings: "using Moq.Protected;"));
        ExtractedAssertions fakeItEasy = Single(XUnit("A.CallTo(() => gateway.Send()).MustHaveHappened();"));

        Assert.Empty(moq.Assertions);
        Assert.Equal("Verify", Assert.Single(moq.HelperCalls).Name);
        Assert.Empty(nsubstitute.Assertions);
        Assert.Empty(nsubstitute.HelperCalls);
        Assert.Equal("moq:Verify(Times.Once)", Assert.Single(subNamespace.Assertions).Matcher);
        Assert.Equal("fakeiteasy:MustHaveHappened", Assert.Single(fakeItEasy.Assertions).Matcher);
    }

    [Theory]
    [InlineData("catch (MockException) { }", "gateway.Verify(g => g.Send(), Times.Once());", true)]
    [InlineData("catch (ReceivedCallsException) { }", "gateway.Received(1).Send();", true)]
    [InlineData("catch (ExpectationException) { }", "A.CallTo(() => gateway.Send()).MustHaveHappened();", true)]
    [InlineData("catch (XunitException) { }", "gateway.Verify(g => g.Send(), Times.Once());", false)]
    [InlineData("catch (MockException) { }", "gateway.Received(1).Send();", false)]
    public void MockLibrariesThrowTheirOwnExceptions(string clause, string call, bool swallowed) =>
        Assert.Equal(swallowed, OnlyMockFact($"try {{ {call} }} {clause}").Site?.Swallowed == true);

    private static AssertionFact OnlyMockFact(string body) => Assert.Single(Single(MockTest(body)).Assertions);

    private static string MockTest(string body) => XUnit(body, usings: "using Moq;\nusing NSubstitute;\nusing FakeItEasy;");

    private static AssertionFact OnlyFact(string body, string members = "") =>
        Assert.Single(Single(XUnit(body, members, "using System.Text.RegularExpressions;\nusing System.Threading.Tasks;")).Assertions);

    private static AssertionLevel Level(string level) => Enum.Parse<AssertionLevel>(level, ignoreCase: true);

    private static string FactsJsonRole(ParameterRole role) => role switch
    {
        ParameterRole.LowerBound => "lowerBound",
        ParameterRole.UpperBound => "upperBound",
        _ => role.ToString(),
    };

}
