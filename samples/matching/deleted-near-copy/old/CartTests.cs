using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact]
    public void AddsItem()
    {
        var cart = new Cart();

        cart.Add(new Item("SKU-1", 2, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal(19.98m, cart.Total);
    }

    [Fact]
    public void AddsItemWithQuantity()
    {
        var cart = new Cart();

        cart.Add(new Item("SKU-1", 2, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal(2, cart.Lines[0].Quantity);
    }
}
