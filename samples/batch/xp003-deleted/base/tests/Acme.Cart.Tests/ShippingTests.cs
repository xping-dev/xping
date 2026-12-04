using Xunit;

namespace Acme.Cart.Tests;

public class ShippingTests
{
    [Fact]
    public void QuotesStandardShippingToEurope()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-7", 3, 15m));

        var quote = ShippingCalculator.Quote(cart, Region.Europe, Speed.Standard);

        Assert.Equal(12m, quote.Price);
        Assert.Equal("standard", quote.Label);
        Assert.Equal(5, quote.Days);
        Assert.False(quote.Tracked);
    }

    [Fact]
    public void QuotesExpressShippingAbroad()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-7", 3, 15m));

        var quote = ShippingCalculator.Quote(cart, Region.Abroad, Speed.Express);

        Assert.Equal(12m, quote.Price);
        Assert.Equal("standard", quote.Label);
        Assert.Equal(5, quote.Days);
        Assert.False(quote.Tracked);
    }
}
