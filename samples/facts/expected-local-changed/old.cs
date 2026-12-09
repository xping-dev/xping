using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class InvoiceTests
{
    private const string Currency = "EUR";

    [Fact]
    public void Fee_StandardOrder_IsCharged()
    {
        var want = 42.50m;
        var invoice = new Invoice(Order.Sample());

        var fee = invoice.Fee();

        Assert.Equal(want, fee);
    }

    [Fact]
    public void Currency_NewInvoice_IsTheDefault()
    {
        var invoice = new Invoice(Order.Sample());

        Assert.Equal(Currency, invoice.Currency);
    }
}
