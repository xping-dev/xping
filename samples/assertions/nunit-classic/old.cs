using System;
using System.IO;
using System.Threading.Tasks;
using Acme.Billing;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace Acme.Billing.Tests;

// NUnit 3: the classic members on Assert.
[TestFixture]
public class LegacyInvoiceTests
{
    private readonly InvoiceRepository repository = new();

    [Test]
    public void TotalWeakened()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.AreEqual(30.00m, invoice.Total);
        Assert.GreaterOrEqual(invoice.Total, 30.00m);
        Assert.LessOrEqual(invoice.Total, 30.00m);
    }

    [Test]
    public void RateToleranceLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.AreEqual(1.0825, rate.Value, 0.0001);
        Assert.AreEqual(1.0825, rate.Value, 0.0001, "rate of {0}", rate.Currency);
    }

    [Test]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        Assert.AreSame(repository.Find(42), invoice);
    }

    [Test]
    public void NoDiscount()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.IsNull(invoice.Discount);
        Assert.Null(invoice.Coupon);
    }

    [Test]
    public void Settled()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.Zero(invoice.Balance);
        Assert.IsEmpty(invoice.Credits);
        Assert.AreEqual(3, invoice.Lines.Count);
    }

    [Test]
    public void NoSpread()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.IsNaN(rate.Spread);
    }

    [Test]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.IsTrue(invoice.IsPaid);
        Assert.True(invoice.IsSent);
        Assert.IsFalse(invoice.IsOverdue, "a paid invoice is never overdue");
        Assert.False(invoice.IsVoid);
    }

    [Test]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Greater(invoice.Total, 29.99m);
        Assert.Less(invoice.Total, 30.01m);
        Assert.Positive(invoice.Total);
        Assert.Negative(invoice.Refund);
    }

    [Test]
    public void HasVat()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Contains("VAT", invoice.Taxes);
    }

    [Test]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        Assert.IsInstanceOf<PaidInvoice>(invoice);
        Assert.IsInstanceOf(typeof(PaidInvoice), invoice);
        Assert.IsAssignableFrom<PaidInvoice>(invoice);
        Assert.IsAssignableFrom(typeof(PaidInvoice), invoice);
    }

    [Test]
    public void PayingNothingThrows()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Throws<InvalidOperationException>(() => invoice.Pay(0m));
        Assert.Throws(typeof(InvalidOperationException), () => invoice.Pay(0m));
        Assert.Catch<InvalidOperationException>(() => invoice.Pay(0m));
        Assert.Catch(typeof(InvalidOperationException), () => invoice.Pay(0m));
    }

    [Test]
    public async Task PayingNothingThrowsAsync()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await invoice.PayAsync(0m));
        Assert.ThrowsAsync(typeof(InvalidOperationException), () => invoice.PayAsync(0m));
        Assert.CatchAsync<InvalidOperationException>(() => invoice.PayAsync(0m));
        Assert.CatchAsync(typeof(InvalidOperationException), () => invoice.PayAsync(0m));
        await invoice.SettleAsync();
    }

    [Test]
    public void RefundsAreNotSupported()
    {
        if (!Features.Refunds)
            Assert.Fail("refunds are not supported");
    }

    [Test]
    public void Archived()
    {
        Assume.That(Features.Archive, Is.True);
        Assert.Ignore("archive is being rewritten");
    }

    [Test]
    public void Multiple()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Multiple(() =>
        {
            Assert.AreEqual(30.00m, invoice.Total);
            Assert.AreEqual("EUR", invoice.Currency);
        });
    }

    [Test]
    public async Task MultipleAsync()
    {
        var invoice = Invoice.For(3, 10.00m);
        await Assert.MultipleAsync(async () =>
        {
            Assert.AreEqual(30.00m, await invoice.TotalAsync());
        });
    }

    [Test]
    public void MultipleScope()
    {
        var invoice = Invoice.For(3, 10.00m);
        using (Assert.EnterMultipleScope())
        {
            Assert.AreEqual(30.00m, invoice.Total);
            Assert.AreEqual("EUR", invoice.Currency);
        }
    }

    [Test]
    public void ConditionForm()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total == 30.00m);
        Assert.That(invoice.IsOpen, "a new invoice is open");
    }

    [Test]
    public void Unrecognized()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.AreEqual(30.00m, invoice.Total, tolerance, culture);
        Assert.AreEqualish(30.00m, invoice.Total);
    }
}

// NUnit 4: the classic members moved to ClassicAssert.
public class InvoiceTests
{
    private readonly InvoiceRepository repository = new();

    [Test]
    public void TotalWeakened()
    {
        var invoice = Invoice.For(3, 10.00m);
        ClassicAssert.AreEqual(30.00m, invoice.Total);
        ClassicAssert.GreaterOrEqual(invoice.Total, 30.00m);
        ClassicAssert.LessOrEqual(invoice.Total, 30.00m);
    }

    [Test]
    public void RateToleranceLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        ClassicAssert.AreEqual(1.0825, rate.Value, 0.0001);
    }

    [Test]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        ClassicAssert.AreSame(repository.Find(42), invoice);
    }

    [Test]
    public void NoDiscount()
    {
        var invoice = Invoice.For(3, 10.00m);
        ClassicAssert.IsNull(invoice.Discount);
        ClassicAssert.Null(invoice.Coupon);
    }

    [Test]
    public void Settled()
    {
        var invoice = Invoice.Paid(30.00m);
        ClassicAssert.Zero(invoice.Balance);
        ClassicAssert.IsEmpty(invoice.Credits);
        ClassicAssert.AreEqual(3, invoice.Lines.Count);
    }

    [Test]
    public void NoSpread()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        ClassicAssert.IsNaN(rate.Spread);
    }

    [Test]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        ClassicAssert.IsTrue(invoice.IsPaid);
        ClassicAssert.True(invoice.IsSent);
        ClassicAssert.IsFalse(invoice.IsOverdue);
        ClassicAssert.False(invoice.IsVoid);
    }

    [Test]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        ClassicAssert.Greater(invoice.Total, 29.99m);
        ClassicAssert.Less(invoice.Total, 30.01m);
        ClassicAssert.Positive(invoice.Total);
        ClassicAssert.Negative(invoice.Refund);
    }

    [Test]
    public void HasVat()
    {
        var invoice = Invoice.For(3, 10.00m);
        ClassicAssert.Contains("VAT", invoice.Taxes);
    }

    [Test]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        ClassicAssert.IsInstanceOf<PaidInvoice>(invoice);
        ClassicAssert.IsInstanceOf(typeof(PaidInvoice), invoice);
        ClassicAssert.IsAssignableFrom<PaidInvoice>(invoice);
        ClassicAssert.IsAssignableFrom(typeof(PaidInvoice), invoice);
    }

    [Test]
    public void LinesExact()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.AreEqual(new[] { "Widget", "Gadget" }, invoice.Skus);
        CollectionAssert.AreEqual(new[] { "Widget", "Gadget" }, invoice.Skus, StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(new[] { "Gadget", "Widget" }, invoice.Skus);
        CollectionAssert.IsEmpty(invoice.Credits);
    }

    [Test]
    public void LinesPartial()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.Contains(invoice.Skus, "Widget");
        CollectionAssert.IsSubsetOf(invoice.Skus, Catalog.Skus);
        CollectionAssert.IsSupersetOf(invoice.Skus, new[] { "Widget" });
        CollectionAssert.IsOrdered(invoice.Lines);
        CollectionAssert.IsOrdered(invoice.Lines, new LineComparer());
        CollectionAssert.AllItemsAreUnique(invoice.Skus);
        CollectionAssert.AllItemsAreNotNull(invoice.Lines);
        CollectionAssert.AllItemsAreInstancesOfType(invoice.Lines, typeof(Line));
    }

    [Test]
    public void Reference()
    {
        var invoice = repository.Find(42);
        StringAssert.Contains("0042", invoice.Reference);
        StringAssert.StartsWith("INV-", invoice.Reference);
        StringAssert.EndsWith("42", invoice.Reference);
        StringAssert.IsMatch("^INV-[0-9]{4}$", invoice.Reference);
        StringAssert.AreEqualIgnoringCase("inv-0042", invoice.Reference);
    }

    [Test]
    public void Export()
    {
        var export = Exporter.Write(Invoice.For(3, 10.00m));
        FileAssert.AreEqual("expected/invoice.pdf", export.File);
        DirectoryAssert.AreEqual("expected/archive", export.Folder);
        FileAssert.Exists(export.File);
        DirectoryAssert.Exists(export.Folder);
    }
}
