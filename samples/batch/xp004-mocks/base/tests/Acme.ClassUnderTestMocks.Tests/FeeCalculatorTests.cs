using System.Threading.Tasks;
using Acme.Billing;
using Acme.Catalog;
using Xunit;

namespace Acme.ClassUnderTestMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void NameConstructionAndActingCall_IsHigh()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        var fee = calc.Calculate(new Order(10m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void AConstructionAlone_IsNoGuess()
    {
        var order = new Order(10m);

        Assert.Equal(10m, 10m);
    }

    [Fact]
    public void ATieBrokenByTheName()
    {
        // FeeCalculator: name + construction; FeeFormatter: construction + actingCall.
        var formatter = new FeeFormatter();

        Assert.Equal("42.50", formatter.Format(42.50m));
        Assert.NotNull(new FeeCalculator(TaxTable.Default));
    }

    [Fact]
    public void TheFallbackActingCall()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        calc.Recalculate();

        Assert.True(true);
    }

    [Fact]
    public async Task AnAwaitedFallbackThroughWaitAsync()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        await calc.RecalculateAsync().ConfigureAwait(false);

        Assert.True(true);
    }

    public class Nested
    {
        [Fact]
        public void ANestedClassTakesTheNearestSuffix()
        {
            Assert.Equal(1, FeeCalculator.Version);
        }
    }
}

public class ParameterTests
{
    [Fact]
    public void ConstructionAndActingCall_IsMedium()
    {
        var converter = new CurrencyConverter(RateTable.Fixed(1.0825m));

        Assert.Equal(108.25, converter.ConvertToUsd(100.0), 2);
    }

    [Fact]
    public void ATie_IsNoGuess()
    {
        var converter = new CurrencyConverter(RateTable.Fixed(1.0825m));
        var rater = new DiscountRater();

        Assert.Equal(108.25, converter.ConvertToUsd(100.0), 2);
        Assert.Equal(5, rater.Rate(Customer.Sample()));
    }

    [Fact]
    public void AStaticActingCall_GivesNoSignal()
    {
        Assert.Equal(3, Catalog.Load().Prices.Count);
    }
}

public class PriceRuleRegistryTests
{
    [Fact]
    public void NameAlone_IsLow()
    {
        Assert.NotEmpty(PriceRuleRegistry.Default.Rules);
    }
}

public class SiteTests
{
    [Fact]
    public void ANameNotInTheBody_NamesNothing()
    {
        var catalog = Catalog.Load();

        Assert.NotNull(catalog);
    }
}

public class PriceRuleTests<TRule> where TRule : IPriceRule, new()
{
    [Fact]
    public void AGenericClassAndATypeParameter_NameNothing()
    {
        var rule = new TRule();

        Assert.Equal(10m, rule.Apply(10m));
    }
}

public class ReceiptTest
{
    [Fact]
    public void Test() => Assert.NotNull(Receipt.Empty);
}

public class ReceiptSpecs
{
    [Fact]
    public void Specs() => Assert.NotNull(Receipt.Empty);
}

public class ReceiptSpec
{
    [Fact]
    public void Spec() => Assert.NotNull(Receipt.Empty);
}

public class ReceiptShould
{
    [Fact]
    public void Should() => Assert.NotNull(Receipt.Empty);
}

public class ReceiptFixture
{
    [Fact]
    public void Fixture() => Assert.NotNull(Receipt.Empty);
}

public class Tests
{
    [Fact]
    public void AnEmptyName_NamesNothing() => Assert.NotNull(Receipt.Empty);
}
