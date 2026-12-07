using Xunit;

namespace Acme.Cart.Tests;

public class DiscountTests
{
    [Fact]
    public void TenPercentCode()
    {
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 1, 100m));

        cart.ApplyCode("TEN");

        Assert.Equal(90m, cart.Total);
        Assert.Equal(10m, cart.Discount);
    }

    [Fact]
    public void TwentyPercentCode()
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
