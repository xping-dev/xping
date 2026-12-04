using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact]
    public void Total()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 2, 9.99m));
        cart.Add(new Item("SKU-2", 1, 5.00m));
        Assert.Equal(24.98m, cart.Total);
    }

    [Fact]
    public void StartsEmpty()
    {
        var cart = new Cart();

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }
}
