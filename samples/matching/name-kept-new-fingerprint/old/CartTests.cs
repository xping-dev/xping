using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact, TestFingerprint("3b9e0d4c-applies-tax")]
    public void AppliesTax()
    {
        var cart = new Cart(TaxRate.Of(0.2m));
        cart.Add(new Item("SKU-1", 1, 100m));

        Assert.Equal(20m, cart.Tax);
        Assert.Equal(120m, cart.Total);
    }
}
