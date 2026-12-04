using Xunit;

namespace Acme.Cart.Tests;

public class ShippingTests
{
    // Both quotes above were deleted and this one added: it is as close to one as to the other.
    [Fact]
    public void QuotesStandardShippingAbroad()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-7", 3, 15m));

        var quote = ShippingCalculator.Quote(cart, Region.Abroad, Speed.Standard);

        Assert.Equal(12m, quote.Price);
        Assert.Equal("standard", quote.Label);
        Assert.Equal(5, quote.Days);
        Assert.False(quote.Tracked);
    }
}
