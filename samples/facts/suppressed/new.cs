using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class LedgerTests
{
    // xping:ignore XP001: requirement changed, see #123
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
        // xping:ignore XP001, XP002: moved to the integration suite
        var ledger = new Ledger();

        var result = ledger.Post(Entry.Unbalanced());

        Assert.False(result.Succeeded);
    }

    // xping:ignore XP003
    [Fact]
    public void Close_EmptyPeriod_Succeeds()
    {
        var ledger = new Ledger();

        var result = ledger.Close(Period.Empty());

        Assert.True(result.Succeeded);
    }
}
