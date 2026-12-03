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
        Assert.Equal(30.00m, invoice.Total);
    }

    [Fact]
    public void TotalWeakenedToNotEqual()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.StrictEqual(30.00m, invoice.Total);
    }

    [Fact]
    public void TotalWeakenedToNotStrictEqual()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Equal(30.00m, invoice.Total);
    }

    [Fact]
    public void RatePrecisionLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.Equal(1.0825, rate.Value, 4);
        Assert.Equal(1.0825, rate.Value, 4, MidpointRounding.AwayFromZero);
    }

    [Fact]
    public void RateToleranceLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.Equal(1.0825, rate.Value, 0.0001);
    }

    [Fact]
    public void IssueTimeLoosened()
    {
        var invoice = Invoice.IssuedAt(Clock.Now);
        Assert.Equal(Clock.Now, invoice.IssuedAt);
    }

    [Fact]
    public void LinesComparedThenEquivalent()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Equal(ExpectedLines, invoice.Lines, new LineComparer());
    }

    [Fact]
    public void CustomerNameIgnoresCase()
    {
        var invoice = Invoice.For("ACME Corp");
        Assert.Equal("ACME Corp", invoice.Customer, ignoreCase: false);
    }

    [Fact]
    public void NotesIgnoreWhiteSpace()
    {
        var invoice = Invoice.WithNotes("Paid\nin full");
        Assert.Equal("Paid\nin full", invoice.Notes);
        Assert.Equal("Paid\nin full", invoice.Notes);
        Assert.Equal("Paid\nin full", invoice.Notes);
    }

    [Fact]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        Assert.Same(repository.Find(42), invoice);
    }

    [Fact]
    public void NewInvoiceHasNoDiscount()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Null(invoice.Discount);
    }

    [Fact]
    public void PaidFlags()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.True(invoice.IsPaid);
        Assert.False(invoice.IsOverdue, "a paid invoice is never overdue");
    }

    [Fact]
    public void OneLine()
    {
        var invoice = Invoice.For(1, 10.00m);
        Assert.Single(invoice.Lines);
    }

    [Fact]
    public void NoCredits()
    {
        var invoice = Invoice.For(1, 10.00m);
        Assert.Empty(invoice.Credits);
    }

    [Fact]
    public void LinesInOrder()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.Collection(invoice.Lines,
            line => Assert.Equal("Widget", line.Sku),
            line => Assert.Equal("Gadget", line.Sku));
    }

    [Fact]
    public void TaxesExact()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Equal(new[] { "VAT" }, invoice.Taxes);
        Assert.Equal(new[] { "VAT" }, invoice.Taxes);
    }

    [Fact]
    public void ReferenceExact()
    {
        var invoice = repository.Find(42);
        Assert.Equal("INV-0042", invoice.Reference);
        Assert.Equal("INV-0042", invoice.Reference);
        Assert.Equal("INV-0042", invoice.Reference);
        Assert.Equal("INV-0042", invoice.Reference);
    }

    [Fact]
    public void TagsExact()
    {
        var invoice = repository.Find(42);
        Assert.Equal(ExpectedTags, invoice.Tags);
        Assert.Equal(ExpectedTags, invoice.Tags);
        Assert.Equal(ExpectedTags, invoice.Tags);
        Assert.Equal(ExpectedTags, invoice.Tags);
        Assert.Equal(ExpectedTags, invoice.Tags);
    }

    [Fact]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        Assert.IsType<PaidInvoice>(invoice);
        Assert.IsType(typeof(PaidInvoice), invoice);
        Assert.IsType<PaidInvoice>(invoice, exactMatch: true);
        Assert.IsNotType<DraftInvoice>(invoice);
        Assert.IsNotType(typeof(DraftInvoice), invoice);
        Assert.IsNotAssignableFrom<IDraft>(invoice);
        Assert.IsNotAssignableFrom(typeof(IDraft), invoice);
    }

    [Fact]
    public void PayingNothingThrows()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Throws<InvalidOperationException>(() => invoice.Pay(0m));
        Assert.Throws<ArgumentOutOfRangeException>("amount", () => invoice.Pay(-1m));
    }

    [Fact]
    public async Task PayingNothingThrowsAsync()
    {
        var invoice = Invoice.For(3, 10.00m);
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoice.PayAsync(0m));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>("amount", () => invoice.PayAsync(-1m));
    }

    [Fact]
    public async Task PayingRaisesPaid()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Raises<PaidEventArgs>(h => invoice.Paid += h, h => invoice.Paid -= h, () => invoice.Pay(30.00m));
        await Assert.RaisesAsync<PaidEventArgs>(h => invoice.Paid += h, h => invoice.Paid -= h, () => invoice.PayAsync(30.00m));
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
        Assert.Equal(1.0825, rate.Value, 4);
    }

    [Fact]
    public void WhollyEquivalent()
    {
        var invoice = repository.Find(42);
        Assert.Equivalent(Expected.Invoice, invoice);
    }

    private static readonly string[] ExpectedTags = ["paid", "eu"];

    private static readonly Line[] ExpectedLines = [new Line("Widget", 10.00m)];
}
