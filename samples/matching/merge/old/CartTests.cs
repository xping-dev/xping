using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact]
    public void AddingAnItemAddsALine()
    {
        var cart = Cart.With(new Item("SKU-1", 2, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal("SKU-1", cart.Lines[0].Sku);
        Assert.Equal(9.99m, cart.Lines[0].UnitPrice);
    }

    [Fact]
    public void AddingAnItemUpdatesTheTotals()
    {
        var cart = Cart.With(new Item("SKU-1", 2, 9.99m));

        Assert.Equal(19.98m, cart.Total);
        Assert.Equal(2, cart.ItemCount);
        Assert.False(cart.IsEmpty);
    }

    [Fact]
    public void StartsEmpty()
    {
        var cart = new Cart();

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }
}
