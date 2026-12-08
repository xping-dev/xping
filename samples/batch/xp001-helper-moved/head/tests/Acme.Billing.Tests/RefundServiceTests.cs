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

        AssertionHelpers.AssertRefund(refund, invoice, 40.00m, 60.00m);
    }
}
