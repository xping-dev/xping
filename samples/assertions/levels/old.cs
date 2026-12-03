using System;
using System.Linq;
using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class LevelTests
{
    [Fact]
    public void ExactChecksBecomeNegative()
    {
        var invoice = Invoices.Last;
        Assert.Equal(30.00m, invoice.Total);
        Assert.Same(Invoices.Last, invoice);
        Assert.Contains("VAT", invoice.Taxes);
        Assert.Matches("^INV-", invoice.Reference);
        Assert.InRange(invoice.Total, 29.00m, 31.00m);
        Assert.IsType<PaidInvoice>(invoice);
    }

    [Fact]
    public void ASpecificExceptionBecomesAnyException()
    {
        var invoice = Invoices.Last;
        Assert.Throws<InvalidOperationException>(() => invoice.Pay(0m));
        Assert.ThrowsAny<ArgumentException>(() => invoice.Pay(-1m));
        Assert.Throws<InvalidOperationException>(() => invoice.Refund(0m));
        Assert.Throws<InvalidOperationException>(() => invoice.Void());
    }

    [Fact]
    public void NotEmptySpellingsAgree()
    {
        var invoice = Invoices.Last;
        Assert.NotEmpty(invoice.Lines);
        Assert.NotEmpty(invoice.Taxes);
        Assert.NotEmpty(invoice.Tags);
        Assert.NotEmpty(invoice.Credits);
        Assert.NotEmpty(invoice.Notes);
    }

    [Fact]
    public void RealLowerBoundsStay()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.Lines.Count > 1);
        Assert.True(invoice.Lines.Count >= 2);
    }
}
