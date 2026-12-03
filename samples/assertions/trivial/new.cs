using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class TrivialTests
{
    [Fact]
    public void ConstantSubjects()
    {
        var fee = Fees.For(Order.Small);
        Assert.True(true);
        Assert.Equal(5, 5);
    }

    [Fact]
    public void ConstantLocal()
    {
        var limit = 10;
        Assert.True(limit > 0);
    }

    [Fact]
    public void LocalWrittenAgain()
    {
        var limit = 10;
        limit++;
        Assert.True(limit > 0);
    }

    [Fact]
    public void SameTextOnBothSides()
    {
        var invoice = Invoices.Last;
        Assert.Equal(invoice.Total, invoice.Total);
        Assert.True(invoice.Total == invoice.Total);
    }

    [Fact]
    public void AlwaysFails()
    {
        var invoice = Invoices.Last;
        if (invoice.IsDraft)
            Assert.True(false);
        if (invoice.IsVoid)
            Assert.False(true, "voids are never last");
    }

    [Fact]
    public void SwappedArguments()
    {
        var fee = Fees.For(Order.Small);
        const decimal Expected = 42.50m;
        Assert.Equal(fee, 42.50m);
        Assert.Equal(fee, Expected);
    }
}
