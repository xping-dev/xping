using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact]
    public void StartsEmpty()
    {
        var cart = new Cart();

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }

    [Fact]
    public void ShippingIsFreeOverFifty()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 1, 60m));

        var quote = ShippingCalculator.Quote(cart, Region.Domestic);

        Assert.Equal(0m, quote.Price);
        Assert.Equal("free", quote.Label);
    }
}
