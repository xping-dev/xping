using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class LedgerTests
{
    [Fact]
    public void Post_BalancedEntry_Succeeds()
    {
        var ledger = new Ledger();

        var result = ledger.Post(Entry.Balanced(100.00m));

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Post_UnbalancedEntry_IsRejected()
    {
        var ledger = new Ledger();

        var result = ledger.Post(Entry.Unbalanced());

        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Close_EmptyPeriod_Succeeds()
    {
        var ledger = new Ledger();

        var result = ledger.Close(Period.Empty());

        Assert.True(result.Succeeded);
    }
}
