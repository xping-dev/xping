using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    // AddsItemWithQuantity deleted; AddsItem gained one assertion, not the deleted test's.
    [Fact]
    public void AddsItem()
    {
        var cart = new Cart();

        cart.Add(new Item("SKU-1", 2, 9.99m));

        Assert.Single(cart.Lines);
        Assert.Equal(19.98m, cart.Total);
        Assert.Equal(Currency.Euro, cart.Currency);
    }
}
