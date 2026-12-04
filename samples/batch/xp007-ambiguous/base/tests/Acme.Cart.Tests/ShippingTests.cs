using Xunit;

namespace Acme.Cart.Tests;

public class ShippingTests
{
    [Fact]
    [TestFingerprint("5e0b9d27-3a6c-4f81-b2d4-8c7f1e0a6935")]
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
}
