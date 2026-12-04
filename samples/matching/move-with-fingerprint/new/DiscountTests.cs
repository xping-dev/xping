using Xunit;

namespace Acme.Cart.Tests;

public class DiscountTests
{
    // Moved out of CartTests and rewritten; the fingerprint says it is the same test.
    [Fact, TestFingerprint("7f3c2a10-applies-discount")]
    public void TenPercentCodeTakesATenthOff()
    {
        var discounted = Cart.With(new Item("SKU-1", 1, 100m)).WithCode("TEN");

        Assert.Equal(90m, discounted.Total);
        Assert.Equal("TEN", discounted.AppliedCode);
    }
}
