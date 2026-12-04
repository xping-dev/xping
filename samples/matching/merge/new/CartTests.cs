using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    // The two "adding an item" tests folded into one, with one new check.
    [Fact]
    public void AddingAnItem()
    {
        var cart = Cart.With(new Item("SKU-1", 2, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal("SKU-1", cart.Lines[0].Sku);
        Assert.Equal(9.99m, cart.Lines[0].UnitPrice);
        Assert.Equal(19.98m, cart.Total);
        Assert.Equal(2, cart.ItemCount);
        Assert.False(cart.IsEmpty);
        Assert.Null(cart.AppliedCode);
    }

    [Fact]
    public void StartsEmpty()
    {
        var cart = new Cart();

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }
}
