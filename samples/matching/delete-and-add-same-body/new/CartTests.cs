using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact]
    public void StartsEmpty()
    {
        var cart = new Cart();

        Assert.Empty(cart.Lines);
        Assert.Equal(0m, cart.Total);
    }
}
