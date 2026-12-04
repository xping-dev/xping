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

    [Fact, TestFingerprint("7f3c2a10-applies-discount")]
    public void AppliesDiscount()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 1, 100m));

        cart.ApplyCode("TEN");

        Assert.Equal(90m, cart.Total);
    }
}
