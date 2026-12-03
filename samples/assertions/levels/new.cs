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
        Assert.NotEqual(0m, invoice.Total);
        Assert.NotSame(Invoices.First, invoice);
        Assert.DoesNotContain("GST", invoice.Taxes);
        Assert.DoesNotMatch("^TMP-", invoice.Reference);
        Assert.NotInRange(invoice.Total, 0m, 1m);
        Assert.IsNotType<DraftInvoice>(invoice);
    }

    [Fact]
    public void ASpecificExceptionBecomesAnyException()
    {
        var invoice = Invoices.Last;
        Assert.ThrowsAny<Exception>(() => invoice.Pay(0m));
        Assert.ThrowsAny<System.Exception>(() => invoice.Pay(-1m));
        Assert.Throws<global::System.Exception>(() => invoice.Refund(0m));
        Assert.Throws(typeof(Exception), () => invoice.Void());
    }

    [Fact]
    public void NotEmptySpellingsAgree()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.Lines.Count > 0);
        Assert.True(invoice.Taxes.Length >= 1);
        Assert.True(invoice.Tags.Any());
        Assert.True(invoice.Credits.Count() != 0);
        Assert.False(invoice.Notes.Length == 0);
    }

    [Fact]
    public void RealLowerBoundsStay()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.Lines.Count > 0);
        Assert.True(invoice.Lines.Count >= 0);
    }
}
