using System.Linq;
using System.Text.RegularExpressions;
using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class FeeConditionTests
{
    [Fact]
    public void Bounds()
    {
        var fee = Fees.For(Order.Small);
        Assert.True(fee > -1);
        Assert.True(fee >= 5);
        Assert.True(fee < 1000);
        Assert.True(fee <= 1000);
    }

    [Fact]
    public void BoundsWithTheConstantOnTheLeft()
    {
        var fee = Fees.For(Order.Small);
        Assert.True(-1 < fee);
        Assert.True(1000 >= fee);
    }

    [Fact]
    public void BoundByAnotherValue()
    {
        var fee = Fees.For(Order.Small);
        var limit = Fees.Limit(Order.Small);
        Assert.True(fee <= limit);
    }

    [Fact]
    public void Equalities()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Equal(30.00m, invoice.Total);
        Assert.True(invoice.Total >= 30.00m);
        Assert.True(invoice.Total.Equals(30.00m));
        Assert.True(Equals(invoice.Total, 30.00m));
        Assert.True(object.Equals(invoice.Total, 30.00m));
        Assert.True(string.Equals(invoice.Reference, "INV-0042"));
        Assert.True(ReferenceEquals(Invoices.Last, invoice));
        Assert.True(invoice.Taxes.SequenceEqual(new[] { "VAT" }));
    }

    [Fact]
    public void Nulls()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.True(null == invoice.Discount);
        Assert.Null(invoice.Discount);
    }

    [Fact]
    public void NegativeForms()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.True(0m != invoice.Total);
        Assert.True(invoice.Discount != null);
        Assert.True(invoice.Discount is not null);
        Assert.True(invoice is not DraftInvoice);
    }

    [Fact]
    public void TypeChecks()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice is Invoice);
        Assert.True(invoice is PaidInvoice paid && paid.Amount > -1);
    }

    [Fact]
    public void PartialMatches()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.Reference.Contains("42"));
        Assert.True(invoice.Reference.StartsWith("INV"));
        Assert.True(invoice.Reference.EndsWith("2"));
        Assert.True(Regex.IsMatch(invoice.Reference, "^INV"));
        Assert.False(invoice.Reference.Contains("TMP"));
        Assert.True(!invoice.Tags.Contains("draft"));
    }

    [Fact]
    public void Collections()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.Lines.Any());
        Assert.True(invoice.Credits.Any());
        Assert.True(invoice.Lines.Any(line => line.Price > 0));
        Assert.True(invoice.Lines.Any(line => line.Price >= 0));
    }

    [Fact]
    public void AndSplitsByRoot()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.Total > 0);
        Assert.True(invoice.Customer == "ACME Corp");
    }

    [Fact]
    public void AndMergesOneRootLikeInRange()
    {
        var fee = Fees.For(Order.Small);
        Assert.InRange(fee, 1, 10);
    }

    [Fact]
    public void OrKeepsTheWeakestPart()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.Total == 10.00m || invoice.Total > 0);
        Assert.True(invoice.IsPaid || invoice.IsWaived || invoice.IsDraft);
    }

    [Fact]
    public void PlainFlags()
    {
        var invoice = Invoices.Last;
        Assert.False(invoice.IsPaid);
        Assert.True(invoice.IsOverdue);
        Assert.True(invoice.IsDraft);
    }

    [Fact]
    public void NegationPushesThrough()
    {
        var fee = Fees.For(Order.Small);
        var invoice = Invoices.Last;
        Assert.True(fee <= 100);
        Assert.True(fee >= 1);
        Assert.True(invoice.Discount is not null);
        Assert.True(invoice.Total != 0m);
    }

    [Fact]
    public void CountsFoldInConditions()
    {
        var invoice = Invoices.Last;
        Assert.Equal(3, invoice.Lines.Count);
        Assert.True(invoice.Lines.Count() <= 10);
    }
}
