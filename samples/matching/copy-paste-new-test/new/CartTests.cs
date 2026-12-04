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
        Assert.Equal(2, cart.Lines[0].Quantity);
        Assert.Equal(19.98m, cart.Total);
    }

    // Copied from AddsItem and edited.
    [Fact]
    public void AddingTheSameItemTwiceMergesTheLines()
    {
        var cart = new Cart();

        cart.Add(new Item("SKU-1", 2, 9.99m));
        cart.Add(new Item("SKU-1", 1, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal(3, cart.Lines[0].Quantity);
        Assert.Equal(29.97m, cart.Total);
    }
}
