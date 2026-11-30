using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class PaymentServiceTests
{
    [Fact]
    public void Pay_ClosedInvoice_Throws()
    {
        var sut = new PaymentService(new InMemoryLedger());
        var invoice = Invoice.Closed();

        Assert.Throws<InvalidOperationException>(() => sut.Pay(invoice));
    }
}
