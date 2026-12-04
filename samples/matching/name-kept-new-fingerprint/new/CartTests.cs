using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    // Same name, a new fingerprint, the body rewritten: still a pair, by name (Q11; XP007's case).
    [Fact, TestFingerprint("c41a7e92-applies-tax")]
    public void AppliesTax()
    {
        var total = Pricing.TotalWithTax(subtotal: 100m, rate: 0.2m);

        Assert.True(total > 100m);
    }
}
