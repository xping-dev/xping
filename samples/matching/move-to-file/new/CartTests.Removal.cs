using Xunit;

namespace Acme.Cart.Tests;

// The removal tests moved to their own part of the class: same name, another file.
public partial class CartTests
{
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
