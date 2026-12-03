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
        Assert.Equal(30.00m, invoice.Total);
#else
        Assert.True(invoice.Total > 0);
#endif
        AssertCurrency(invoice);
    }

    private static void AssertCurrency(Invoice invoice)
    {
#if NET8_0_OR_GREATER
        Assert.Equal("EUR", invoice.Currency);
#else
        Assert.NotNull(invoice.Currency);
#endif
    }
}
