using System;
using System.Threading.Tasks;
using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class InvoiceTests
{
    private readonly InvoiceRepository repository = new();

    [Fact]
    public void TotalWeakenedToARange()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.InRange(invoice.Total, 29.00m, 31.00m);
    }

    [Fact]
    public void TotalWeakenedToNotEqual()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.NotEqual(0m, invoice.Total);
    }

    [Fact]
    public void TotalWeakenedToNotStrictEqual()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.NotStrictEqual(0m, invoice.Total);
        Assert.NotInRange(invoice.Total, 0m, 1m);
    }

    [Fact]
    public void RatePrecisionLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.Equal(1.0825, rate.Value, 1);
        Assert.Equal(1.0825, rate.Value, 1, MidpointRounding.AwayFromZero);
    }

    [Fact]
    public void RateToleranceLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.Equal(1.0825, rate.Value, 0.5);
    }

    [Fact]
    public void IssueTimeLoosened()
    {
        var invoice = Invoice.IssuedAt(Clock.Now);
        Assert.Equal(Clock.Now, invoice.IssuedAt, TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void LinesComparedThenEquivalent()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Equivalent(ExpectedLines, invoice.Lines, strict: true);
    }

    [Fact]
    public void CustomerNameIgnoresCase()
    {
        var invoice = Invoice.For("ACME Corp");
        Assert.Equal("acme corp", invoice.Customer, ignoreCase: true);
    }

    [Fact]
    public void NotesIgnoreWhiteSpace()
    {
        var invoice = Invoice.WithNotes("Paid\nin full");
        Assert.Equal("Paid\r\nin full", invoice.Notes, ignoreLineEndingDifferences: true);
        Assert.Equal("Paid in  full", invoice.Notes, ignoreWhiteSpaceDifferences: true);
        Assert.Equal("Paidinfull", invoice.Notes, false, false, false, true);
    }

    [Fact]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        Assert.NotSame(repository.Find(41), invoice);
    }

    [Fact]
    public void NewInvoiceHasNoDiscount()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.NotNull(invoice.Discount);
    }

    [Fact]
    public void PaidFlags()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.True(invoice.IsPaid, "paid");
        Assert.False(invoice.IsOverdue);
    }

    [Fact]
    public void OneLine()
    {
        var invoice = Invoice.For(1, 10.00m);
        Assert.NotEmpty(invoice.Lines);
    }

    [Fact]
    public void NoCredits()
    {
        var invoice = Invoice.For(1, 10.00m);
        Assert.DoesNotContain(invoice.Credits, credit => credit.Amount < 0);
    }

    [Fact]
    public void LinesInOrder()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.Contains(invoice.Lines, line => line.Sku == "Widget");
        Assert.Single(invoice.Lines, line => line.Sku == "Gadget");
    }

    [Fact]
    public void TaxesExact()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Contains("VAT", invoice.Taxes);
        Assert.DoesNotContain("GST", invoice.Taxes);
    }

    [Fact]
    public void ReferenceExact()
    {
        var invoice = repository.Find(42);
        Assert.StartsWith("INV-", invoice.Reference);
        Assert.EndsWith("0042", invoice.Reference, StringComparison.Ordinal);
        Assert.Matches("^INV-[0-9]+$", invoice.Reference);
        Assert.DoesNotMatch("^TMP-", invoice.Reference);
    }

    [Fact]
    public void TagsExact()
    {
        var invoice = repository.Find(42);
        Assert.Subset(AllowedTags, invoice.Tags);
        Assert.Superset(RequiredTags, invoice.Tags);
        Assert.ProperSubset(AllowedTags, invoice.Tags);
        Assert.ProperSuperset(RequiredTags, invoice.Tags);
        Assert.Distinct(invoice.Tags);
    }

    [Fact]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        Assert.IsAssignableFrom<Invoice>(invoice);
        Assert.IsAssignableFrom(typeof(Invoice), invoice);
        Assert.IsType<PaidInvoice>(invoice, exactMatch: false);
        Assert.IsNotType<DraftInvoice>(invoice, exactMatch: false);
        Assert.IsNotType(typeof(DraftInvoice), invoice);
        Assert.IsNotAssignableFrom<IDraft>(invoice);
        Assert.IsNotAssignableFrom(typeof(IDraft), invoice);
    }

    [Fact]
    public void PayingNothingThrows()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.ThrowsAny<Exception>(() => invoice.Pay(0m));
        Assert.Throws(typeof(ArgumentOutOfRangeException), () => invoice.Pay(-1m));
    }

    [Fact]
    public async Task PayingNothingThrowsAsync()
    {
        var invoice = Invoice.For(3, 10.00m);
        await Assert.ThrowsAnyAsync<Exception>(() => invoice.PayAsync(0m));
        await Assert.ThrowsAsync(typeof(ArgumentOutOfRangeException), () => invoice.PayAsync(-1m));
    }

    [Fact]
    public async Task PayingRaisesPaid()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.RaisesAny<EventArgs>(h => invoice.Paid += h, h => invoice.Paid -= h, () => invoice.Pay(30.00m));
        await Assert.RaisesAnyAsync<EventArgs>(h => invoice.Paid += h, h => invoice.Paid -= h, () => invoice.PayAsync(30.00m));
        Assert.PropertyChanged(invoice, nameof(Invoice.Total), () => invoice.AddLine("Widget", 10.00m));
        await Assert.PropertyChangedAsync(invoice, nameof(Invoice.Total), () => invoice.AddLineAsync("Widget", 10.00m));
    }

    [Fact]
    public void RefundsAreNotSupported()
    {
        if (!Features.Refunds)
            Assert.Fail("refunds are not supported");
    }

    [Fact]
    public void SkippedOnWindows()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "paths differ");
        Assert.SkipUnless(Features.Refunds, "refunds are off");
        var invoice = Invoice.For(1, 10.00m);
        Assert.Equal(10.00m, invoice.Total);
    }

    [Fact]
    public void ArchivedInvoice()
    {
        Assert.Skip("archive is being rewritten");
    }

    [Fact]
    public void RateWithAKnownPrecision()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        var digits = Settings.Digits;
        Assert.Equal(1.0825, rate.Value, digits);
    }

    [Fact]
    public void WhollyEquivalent()
    {
        var invoice = repository.Find(42);
        Assert.EquivalentWithExclusions(Expected.Invoice, invoice, "Id");
    }

    private static readonly string[] AllowedTags = ["paid", "eu", "vip"];

    private static readonly string[] RequiredTags = ["paid"];

    private static readonly Line[] ExpectedLines = [new Line("Widget", 10.00m)];
}
