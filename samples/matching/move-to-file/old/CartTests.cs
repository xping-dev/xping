using Xunit;

namespace Acme.Cart.Tests;

public partial class CartTests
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
    public void RemovesItem()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 1, 4.50m));

        cart.Remove("SKU-1");

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }
}
