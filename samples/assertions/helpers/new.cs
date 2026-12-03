using System.Collections.Generic;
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
        AssertRefund(refund, invoice, 40.00m, 60.00m);
    }

    [Fact]
    public void DefaultParameter()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        AssertState(refund);
    }

    [Fact]
    public void ExtensionMethodHelper()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        refund.MustBePositive();
    }

    [Fact]
    public void ParamsHelper()
    {
        var invoice = Invoice.Paid(100.00m);
        AssertContainsAll(invoice.Taxes, "VAT", "EU");
    }

    [Fact]
    public void TwoCallSites()
    {
        var first = sut.Refund(Invoice.Paid(100.00m), 10.00m);
        var second = sut.Refund(Invoice.Paid(100.00m), 20.00m);
        AssertPositive(first);
        AssertPositive(second);
    }

    [Fact]
    public void NestedHelper()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        AssertSettledAndPositive(refund);
    }

    [Fact]
    public void OverloadedHelper()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        AssertSettled(refund);
    }

    [Fact]
    public void HelperWithoutAssertions()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        Describe(refund);
        Assert.NotNull(refund);
    }

    [Fact]
    public async Task CrossFileHelperNames()
    {
        var refund = sut.Refund(Invoice.Paid(100.00m), 100.00m);
        AssertRefundSettled(refund);
        await VerifyAsync(refund);
        refund.ShouldBeValid();
        Checkout(refund);
        Validate(refund);
    }

    private static void AssertRefund(Refund refund, Invoice invoice, decimal amount, decimal balance)
    {
        Assert.Equal(amount, refund.Amount);
        Assert.Equal(balance, invoice.Balance);
        Assert.Equal(RefundState.Settled, refund.State);
    }

    private static void AssertState(Refund refund, RefundState state = RefundState.Settled)
    {
        Assert.Equal(state, refund.State);
    }

    private static void AssertContainsAll(IEnumerable<string> actual, params string[] taxes)
    {
        Assert.Subset(new HashSet<string>(actual), new HashSet<string>(taxes));
    }

    private static void AssertPositive(Refund refund) => Assert.True(refund.Amount > 0);

    private static void AssertSettledAndPositive(Refund refund)
    {
        Assert.Equal(RefundState.Settled, refund.State);
        AssertPositive(refund);
    }

    private static void AssertSettled(Refund refund) => Assert.Equal(RefundState.Settled, refund.State);

    private static void AssertSettled(Invoice invoice) => Assert.Equal(0m, invoice.Balance);

    private static string Describe(Refund refund) => $"{refund.Amount} {refund.State}";
}

public static class RefundAssertions
{
    public static void MustBePositive(this Refund refund) => Assert.True(refund.Amount > 0);
}
