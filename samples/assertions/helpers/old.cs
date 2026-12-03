using System.Linq;
using System.Threading.Tasks;
using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class RefundServiceTests
{
    private readonly RefundService sut = new();

    [Fact]
    public void PartialRefundSplitsTheAmount()
    {
        var invoice = Invoice.Paid(100.00m);
        var refund = sut.Refund(invoice, 40.00m);
        Assert.Equal(40.00m, refund.Amount);
        Assert.Equal(60.00m, invoice.Balance);
        Assert.Equal(RefundState.Settled, refund.State);
    }

    [Fact]
    public void DefaultParameter()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        Assert.Equal(RefundState.Settled, refund.State);
    }

    [Fact]
    public void ExtensionMethodHelper()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        Assert.True(refund.Amount > 0);
    }

    [Fact]
    public void ParamsHelper()
    {
        var invoice = Invoice.Paid(100.00m);
        Assert.Contains("VAT", invoice.Taxes);
        Assert.Contains("EU", invoice.Taxes);
    }

    [Fact]
    public void TwoCallSites()
    {
        var first = sut.Refund(Invoice.Paid(100.00m), 10.00m);
        var second = sut.Refund(Invoice.Paid(100.00m), 20.00m);
        Assert.True(first.Amount > 0);
        Assert.True(second.Amount > 0);
    }

    [Fact]
    public void NestedHelper()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        Assert.Equal(RefundState.Settled, refund.State);
        Assert.True(refund.Amount > 0);
    }

    [Fact]
    public void OverloadedHelper()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        Assert.Equal(RefundState.Settled, refund.State);
    }

    [Fact]
    public void HelperWithoutAssertions()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        Assert.NotNull(refund);
    }

    [Fact]
    public async Task CrossFileHelperNames()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        Assert.Equal(RefundState.Settled, refund.State);
        Assert.Equal(100.00m, refund.Amount);
        Assert.True(refund.IsValid);
        Assert.Equal(1, Ledger.Entries.Count);
        Assert.True(refund.Validated);
    }
}
