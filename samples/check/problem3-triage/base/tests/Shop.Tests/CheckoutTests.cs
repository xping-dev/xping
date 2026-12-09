using Shop;
using Xunit;

namespace Shop.Tests;

public class CheckoutTests
{
    [Fact]
    public async Task Applies_Voucher()
    {
        var checkout = await Checkout.StartAsync(Cart.Sample());

        await checkout.ApplyAsync(Voucher.Percent(10));

        Assert.Equal(90m, checkout.Total);
    }

    [Fact]
    public void Totals_Order()
    {
        var checkout = new Checkout(Cart.Sample());

        Assert.Equal(100m, checkout.Total);
    }
}
