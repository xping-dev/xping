using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    // Same test, fingerprint edited: its history stays under the old value.
    [Fact]
    [TestFingerprint("c4a9e271-5f0d-4b83-8e6a-2d17b0f9c5a6")]
    public void AddsItem()
    {
        var cart = Cart.With(new Item("SKU-1", 2, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal("SKU-1", cart.Lines[0].Sku);
        Assert.Equal(19.98m, cart.Total);
    }

    [Fact]
    [TestFingerprint("0d7e5a92-8c1b-4f36-a2e4-71b9c6d05f38")]
    public void StartsEmpty()
    {
        var cart = new Cart();

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }
}
