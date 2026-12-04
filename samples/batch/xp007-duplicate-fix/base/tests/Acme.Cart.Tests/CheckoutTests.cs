using Xunit;

namespace Acme.Cart.Tests;

public class CheckoutTests
{
    // Copied from CartTests with its fingerprint some time ago: two tests share one history.
    [Fact]
    [TestFingerprint("6b1f0c3e-2a4d-4e8b-9c71-5d3a8f2e0b14")]
    public void AddsItem()
    {
        var checkout = Checkout.With(new Item("SKU-1", 2, 9.99m));

        Assert.Single(checkout.Lines);
        Assert.Equal("SKU-1", checkout.Lines[0].Sku);
        Assert.Equal(19.98m, checkout.Total);
    }
}
