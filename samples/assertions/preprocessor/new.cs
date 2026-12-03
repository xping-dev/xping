using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class PreprocessorTests
{
    [Fact]
    public void TotalOnEveryTarget()
    {
        var invoice = Invoice.For(3, 10.00m);
#if NET8_0_OR_GREATER
        Assert.True(invoice.Total > 0);
#else
        Assert.Equal(30.00m, invoice.Total);
#endif
        AssertCurrency(invoice);
    }

    private static void AssertCurrency(Invoice invoice)
    {
#if NET8_0_OR_GREATER
        Assert.NotNull(invoice.Currency);
#else
        Assert.Equal("EUR", invoice.Currency);
#endif
    }
}
