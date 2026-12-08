using Xunit;

namespace Acme.Cart.Tests;

public class CheckoutTests
{
    // The copy gets its own fingerprint; the original in CartTests keeps the old one.
    [Fact]
    [TestFingerprint("3d8f1a6c-7e2b-4c09-9f54-b6a0e3d7c128")]
    public void AddsItem()
    {
        var checkout = Checkout.With(new Item("SKU-1", 2, 9.99m));

        Assert.Single(checkout.Lines);
        Assert.Equal("SKU-1", checkout.Lines[0].Sku);
        Assert.Equal(19.98m, checkout.Total);
    }
}
