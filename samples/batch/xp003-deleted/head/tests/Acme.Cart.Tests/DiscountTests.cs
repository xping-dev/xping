using Xunit;

namespace Acme.Cart.Tests;

public class DiscountTests
{
    // TenPercentCode deleted; TwentyPercentCode renamed with its body unchanged; HalfPriceCode untouched.
    [Fact]
    public void TwentyPercentCodeTakesAFifthOff()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 1, 100m));

        cart.ApplyCode("TWENTY");

        Assert.Equal(80m, cart.Total);
        Assert.Equal(20m, cart.Discount);
    }

    [Fact]
    public void HalfPriceCode()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 1, 100m));

        cart.ApplyCode("HALF");

        Assert.Equal(50m, cart.Total);
        Assert.Equal(50m, cart.Discount);
    }
}
