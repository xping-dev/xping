using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

internal static class AssertionHelpers
{
    public static void AssertRefund(Refund refund, Invoice invoice, decimal amount, decimal balance)
    {
        Assert.Equal(amount, refund.Amount);
        Assert.Equal(balance, invoice.Balance);
        Assert.Equal(RefundState.Settled, refund.State);
    }
}
