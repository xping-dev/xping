using System;
using Acme.Billing;
using Xunit;

namespace Acme.ValueOriginMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Literal_AndConstantLocal()
    {
        var limit = 10;

        Assert.True(limit > 0);
        Assert.Equal(5, 5);
    }

    [Fact]
    public void RealCall_ThroughALocal()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        var fee = calc.Calculate(new Order(10m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void StaticCall_AndStaticProperty()
    {
        Assert.Equal(3, Catalog.Load().Prices.Count);
        Assert.Equal(TimeSpan.FromDays(1), Sandbox.RatesAge);
    }

    [Fact]
    public void ASameFileTypesStaticCall()
    {
        Assert.Equal(42.50m, FeeBuilder.Standard().Calculate(new Order(10m)));
    }

    [Fact]
    public void AConstructionAssertedItself()
    {
        Assert.NotNull(new FeeCalculator(TaxTable.Default));
    }

    [Fact]
    public void Foreach_Pattern_Deconstruction_OutVar()
    {
        foreach (var price in Catalog.Load().Prices)
            Assert.True(price.Amount > 0);

        object found = Catalog.Find("apple");
        if (found is Price apple)
            Assert.Equal(10m, apple.Amount);

        var (net, gross) = Catalog.Totals();
        Assert.Equal(10m, net);

        Catalog.TryFind("pear", out var pear);
        Assert.Equal(2.5m, pear.Amount);
    }

    [Fact]
    public void ConstantsThroughDeconstructionForeachAndPattern_AreUnknown()
    {
        var (one, two) = (1, 2);
        Assert.Equal(1, one);

        foreach (var letter in "abc")
            Assert.NotEqual(' ', letter);

        object boxed = 5;
        if (boxed is int five)
            Assert.Equal(5, five);
    }

    [Fact]
    public void ALocalWrittenAgain_IsUnknown()
    {
        var calc = new FeeCalculator(TaxTable.Default);
        var fee = calc.Calculate(new Order(10m));
        fee = fee + 1;

        Assert.Equal(43.50m, fee);
    }

    [Fact]
    public void Arithmetic_IsUnknown()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        Assert.Equal(85m, calc.Calculate(new Order(10m)) * 2);
    }

    [Theory]
    [InlineData(5)]
    public void ATestParameter_IsUnknown(int amount)
    {
        Assert.True(amount > 0);
    }

    [Fact]
    public void EightNames_AreFollowed()
    {
        var calc = new FeeCalculator(TaxTable.Default);
        var n1 = calc.Calculate(new Order(10m));
        var n2 = n1;
        var n3 = n2;
        var n4 = n3;
        var n5 = n4;
        var n6 = n5;
        var n7 = n6;

        Assert.Equal(42.50m, n7);
    }

    [Fact]
    public void ANinthName_IsUnknown()
    {
        var calc = new FeeCalculator(TaxTable.Default);
        var n1 = calc.Calculate(new Order(10m));
        var n2 = n1;
        var n3 = n2;
        var n4 = n3;
        var n5 = n4;
        var n6 = n5;
        var n7 = n6;
        var n8 = n7;

        Assert.Equal(42.50m, n8);
    }

    [Fact]
    public void AHelperWithSubstitution()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        AssertFee(calc.Calculate(new Order(10m)), 42.50m);
    }

    [Fact]
    public void ACountSubject()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        var lines = calc.Breakdown(new Order(10m)).Lines;

        Assert.Equal(3, lines.Count);
    }

    [Fact]
    public void AThrowsAssertion_HasNoValueOrigin()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        Assert.Throws<ArgumentNullException>(() => calc.Calculate(null!));
    }

    private static void AssertFee(decimal actual, decimal expected) => Assert.Equal(expected, actual);

    private static class FeeBuilder
    {
        public static FeeCalculator Standard() => new(TaxTable.Default);
    }
}
