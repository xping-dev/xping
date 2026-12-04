using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact]
    [TestFingerprint("6b1f0c3e-2a4d-4e8b-9c71-5d3a8f2e0b14")]
    public void AddsItem()
    {
        var cart = Cart.With(new Item("SKU-1", 2, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal("SKU-1", cart.Lines[0].Sku);
        Assert.Equal(19.98m, cart.Total);
    }

    // Added without a fingerprint: a later rename would lose its history.
    [Fact]
    public void StartsEmpty()
    {
        var cart = new Cart();

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }
}
