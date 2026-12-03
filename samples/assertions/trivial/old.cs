using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class TrivialTests
{
    [Fact]
    public void ConstantSubjects()
    {
        var fee = Fees.For(Order.Small);
        Assert.True(fee > 0);
        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void ConstantLocal()
    {
        var limit = Fees.Limit(Order.Small);
        Assert.True(limit > 0);
    }

    [Fact]
    public void LocalWrittenAgain()
    {
        var limit = 10;
        limit = Fees.Limit(Order.Small);
        Assert.True(limit > 0);
    }

    [Fact]
    public void SameTextOnBothSides()
    {
        var invoice = Invoices.Last;
        Assert.Equal(30.00m, invoice.Total);
        Assert.True(invoice.Total == 30.00m);
    }

    [Fact]
    public void AlwaysFails()
    {
        var invoice = Invoices.Last;
        if (invoice.IsDraft)
            Assert.Fail("drafts are never last");
        if (invoice.IsVoid)
            Assert.Fail("voids are never last");
    }

    [Fact]
    public void SwappedArguments()
    {
        var fee = Fees.For(Order.Small);
        const decimal Expected = 42.50m;
        Assert.Equal(42.50m, fee);
        Assert.Equal(Expected, fee);
    }
}
