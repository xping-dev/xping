using Xunit;

namespace Acme.Cart.Tests;

public class ShippingTests
{
    [Fact]
    public void DomesticOrdersOverFiftyShipFree()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 1, 60m));

        var quote = ShippingCalculator.Quote(cart, Region.Domestic);

        Assert.Equal(0m, quote.Price);
        Assert.Equal("free", quote.Label);
    }
}
