using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class RefundServiceTests
{
    [Fact]
    public void Refund_PartialAmount_UpdatesTheInvoice()
    {
        var service = new RefundService(new InMemoryLedger());
        var invoice = Invoice.Paid(100.00m);

        var refund = service.Refund(invoice, 40.00m);

        Assert.Equal(40.00m, refund.Amount);
        Assert.Equal(60.00m, invoice.Balance);
        Assert.Equal(RefundState.Settled, refund.State);
    }
}
