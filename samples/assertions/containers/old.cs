using System.Threading.Tasks;
using Acme.Shop;
using Xunit;

namespace Acme.Shop.Tests;

public class CartContainerTests
{
    [Fact]
    public void Multiple()
    {
        var cart = Cart.With("Widget", "Gadget");
        Assert.Equal(2, cart.Items.Count);
        Assert.Equal(25.00m, cart.Total);
    }

    [Fact]
    public void Collection()
    {
        var cart = Cart.With("Widget", "Gadget");
        Assert.Collection(cart.Items,
            item => Assert.Equal("Widget", item.Sku),
            item =>
            {
                Assert.Equal("Gadget", item.Sku);
                Assert.Equal(2, item.Quantity);
            });
    }

    [Fact]
    public async Task AllAsync()
    {
        var cart = Cart.With("Widget", "Gadget");
        await Assert.AllAsync(cart.Items, async item => Assert.True(await Prices.IsKnownAsync(item.Sku)));
    }
}
