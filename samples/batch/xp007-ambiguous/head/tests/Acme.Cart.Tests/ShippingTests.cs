using Xunit;

namespace Acme.Cart.Tests;

public class ShippingTests
{
    // The quote above was renamed with a new fingerprint and copied: it is as close to one as to the
    // other, so neither is its pair.
    [Fact]
    [TestFingerprint("a1c63f08-9d2e-4b75-8e19-0f4b7d2c5a86")]
    public void QuotesStandardShippingToFrance()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-7", 3, 15m));

        var quote = ShippingCalculator.Quote(cart, Region.France, Speed.Standard);

        Assert.Equal(12m, quote.Price);
        Assert.Equal("standard", quote.Label);
        Assert.Equal(5, quote.Days);
        Assert.False(quote.Tracked);
    }

    [Fact]
    [TestFingerprint("f47d2b91-6e3a-4c08-a5b7-2e9c1d0f8436")]
    public void QuotesStandardShippingToSpain()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-7", 3, 15m));

        var quote = ShippingCalculator.Quote(cart, Region.Spain, Speed.Standard);

        Assert.Equal(12m, quote.Price);
        Assert.Equal("standard", quote.Label);
        Assert.Equal(5, quote.Days);
        Assert.False(quote.Tracked);
    }
}
