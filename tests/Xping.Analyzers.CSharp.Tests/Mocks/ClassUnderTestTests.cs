// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Mocks;

/// <summary>Acting calls and the class-under-test guess (Spec 016 §9).</summary>
public sealed class ClassUnderTestTests
{
    [Fact]
    public void ActedOnMarksTheConstructionsActingCallsRunOn()
    {
        string holder = MockHarness.XUnit("""
            var table = new TaxTable();
            var calc = new FeeCalculator(table);
            var sut = calc;
            Assert.Equal(42.50m, sut.Calculate(new Order(10m)));
            """);
        string declared = MockHarness.XUnit(
            "Assert.Equal(42.50m, _sut.Calculate(new Order(10m)));",
            members: "private readonly IFeeCalculator _sut = Create();");
        string inline = MockHarness.XUnit("Assert.Equal(42.50m, new FeeCalculator(TaxTable.Default).Calculate(new Order(10m)));");

        Assert.Equal(
            [("TaxTable", false), ("FeeCalculator", true), ("Order", false)],
            Acted(holder));
        Assert.Equal([("IFeeCalculator", true), ("Order", false)], Acted(declared));
        Assert.Equal([("FeeCalculator", true), ("Order", false)], Acted(inline));
    }

    [Fact]
    public void AnInlineFactoryCallIsAConstructionNotAnActingCall()
    {
        string source = MockHarness.XUnit(
            """
            var fixture = new Fixture();
            Assert.Equal(42.50m, fixture.Create<FeeCalculator>().Calculate(new Order(10m)));
            """,
            usings: "using AutoFixture;");

        Assert.Equal([("Fixture", false), ("FeeCalculator", true), ("Order", false)], Acted(source));
        Assert.Equal(
            new ClassUnderTest
            {
                Type = "FeeCalculator",
                Confidence = Confidence.High,
                From = [ClassUnderTestSignal.Name, ClassUnderTestSignal.Construction, ClassUnderTestSignal.ActingCall],
            },
            MockHarness.OneTest(source).ClassUnderTest,
            Same);
    }

    [Fact]
    public void AConstructionAloneIsNoGuess()
    {
        // Neither FeeCalculator (the class name) nor Order is acted on: test data.
        string source = MockHarness.XUnit("""
            var order = new Order(10m);
            Assert.Equal(10m, 10m);
            """);

        TestFacts test = MockHarness.OneTest(source);

        Assert.Single(test.Constructions);
        Assert.Null(test.ClassUnderTest);
    }

    [Fact]
    public void AFullMockIsNeverACandidate()
    {
        string full = MockHarness.XUnit("""
            var calc = new Mock<IFeeCalculator>();
            calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
            Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
            """);
        string partial = MockHarness.XUnit("""
            var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
            Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
            """);

        Assert.Equal(
            new ClassUnderTest { Type = "FeeCalculator", Confidence = Confidence.Low, From = [ClassUnderTestSignal.Name] },
            MockHarness.OneTest(full).ClassUnderTest,
            Same);
        Assert.Equal(
            new ClassUnderTest
            {
                Type = "FeeCalculator",
                Confidence = Confidence.Medium,
                From = [ClassUnderTestSignal.Name, ClassUnderTestSignal.ActingCall],
            },
            MockHarness.OneTest(partial).ClassUnderTest,
            Same);
    }

    [Fact]
    public void AGenericTestClassNamesNothing()
    {
        const string source = """
            using Xunit;

            namespace Acme.Tests;

            public class PriceRuleTests<TRule> where TRule : IPriceRule, new()
            {
                [Fact]
                public void Applies()
                {
                    var rule = new TRule();
                    Assert.Equal(10m, rule.Apply(PriceRule.Sample));
                }
            }
            """;

        Assert.Null(MockHarness.OneTest(source).ClassUnderTest);
    }

    [Fact]
    public void ANameNotInTheBodyNamesNothing()
    {
        string absent = MockHarness.XUnit("Assert.Equal(3, Catalog.Load().Prices.Count);");
        string present = MockHarness.XUnit("Assert.Equal(1, FeeCalculator.Version);");
        string local = MockHarness.XUnit("""
            var FeeCalculator = Catalog.Load();
            Assert.NotNull(FeeCalculator);
            """);

        Assert.Null(MockHarness.OneTest(absent).ClassUnderTest);
        Assert.Equal("FeeCalculator", MockHarness.OneTest(present).ClassUnderTest?.Type);
        Assert.Null(MockHarness.OneTest(local).ClassUnderTest);
    }

    [Fact]
    public void ATieIsNoGuess()
    {
        string tie = MockHarness.XUnit("""
            var converter = new CurrencyConverter(RateTable.Fixed(1.0825m));
            var rater = new DiscountRater();
            Assert.Equal(108.25, converter.ConvertToUsd(100.0), 2);
            Assert.Equal(5, rater.Rate(Customer.Sample()));
            """);
        string broken = MockHarness.XUnit("""
            var formatter = new FeeFormatter();
            Assert.Equal("42.50", formatter.Format(42.50m));
            Assert.NotNull(new FeeCalculator(TaxTable.Default));
            """);

        Assert.Null(MockHarness.OneTest(tie).ClassUnderTest);
        Assert.Equal(
            new ClassUnderTest
            {
                Type = "FeeCalculator",
                Confidence = Confidence.Medium,
                From = [ClassUnderTestSignal.Name, ClassUnderTestSignal.Construction],
            },
            MockHarness.OneTest(broken).ClassUnderTest,
            Same);
    }

    private static (string Type, bool ActedOn)[] Acted(string source) =>
        [.. MockHarness.OneTest(source).Constructions.Select(c => (c.Type, c.ActedOn))];

    // Records compare their list by reference; compare the guess by value.
    private static bool Same(ClassUnderTest? a, ClassUnderTest? b) =>
        a is null || b is null
            ? a == b
            : a.Type == b.Type && a.Confidence == b.Confidence && a.From.SequenceEqual(b.From);
}
