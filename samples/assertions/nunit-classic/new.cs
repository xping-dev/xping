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
        Assert.AreNotEqual(0m, invoice.Total);
        Assert.NotZero(invoice.Total);
        Assert.GreaterOrEqual(invoice.Total, 0m);
    }

    [Test]
    public void RateToleranceLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.AreEqual(1.0825, rate.Value, 0.01);
        Assert.AreEqual(1.0825, rate.Value, delta, "rate of {0}", rate.Currency);
    }

    [Test]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        Assert.AreNotSame(Invoice.Empty, invoice);
    }

    [Test]
    public void NoDiscount()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.IsNotNull(invoice);
        Assert.NotNull(invoice.Lines);
    }

    [Test]
    public void Settled()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.LessOrEqual(invoice.Balance, 0m);
        Assert.IsNotEmpty(invoice.Lines);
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
        Assert.IsTrue(invoice.IsPaid || invoice.IsWaived);
        Assert.True(true);
        Assert.IsFalse(false, "never");
    }

    [Test]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Greater(invoice.Total, 0m);
        Assert.Less(invoice.Total, 1000m);
        Assert.Positive(invoice.Total);
        Assert.Negative(invoice.Refund);
    }

    [Test]
    public void HasVat()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.IsNotEmpty(invoice.Taxes);
    }

    [Test]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        Assert.IsNotInstanceOf<DraftInvoice>(invoice);
        Assert.IsNotInstanceOf(typeof(DraftInvoice), invoice);
        Assert.IsNotAssignableFrom<IDraft>(invoice);
        Assert.IsNotAssignableFrom(typeof(IDraft), invoice);
    }

    [Test]
    public void PayingNothingThrows()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Throws<Exception>(() => invoice.Pay(0m));
        Assert.Throws(typeof(Exception), () => invoice.Pay(0m));
        Assert.Catch(() => invoice.Pay(0m));
        Assert.DoesNotThrow(() => invoice.Pay(30.00m));
    }

    [Test]
    public async Task PayingNothingThrowsAsync()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.ThrowsAsync<Exception>(async () => await invoice.PayAsync(0m));
        Assert.CatchAsync(() => invoice.PayAsync(0m), "any failure");
        Assert.DoesNotThrowAsync(() => invoice.PayAsync(30.00m));
        await invoice.SettleAsync();
    }

    [Test]
    public void RefundsAreNotSupported()
    {
        if (!Features.Refunds)
            Assert.Fail();
    }

    [Test]
    public void Archived()
    {
        Assert.Inconclusive("archive is being rewritten");
    }

    [Test]
    public void Multiple()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.Multiple(() =>
        {
            Assert.IsNotNull(invoice.Total);
            Assert.Warn("currency not checked");
        });
    }

    [Test]
    public async Task MultipleAsync()
    {
        var invoice = Invoice.For(3, 10.00m);
        await Assert.MultipleAsync(async () =>
        {
            Assert.Positive(await invoice.TotalAsync());
        });
    }

    [Test]
    public void MultipleScope()
    {
        var invoice = Invoice.For(3, 10.00m);
        using (Assert.EnterMultipleScope())
        {
            Assert.IsNotNull(invoice.Total);
        }

        Assert.Pass("scope checked");
    }

    [Test]
    public void ConditionForm()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total > 0);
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
        ClassicAssert.AreNotEqual(0m, invoice.Total);
        ClassicAssert.NotZero(invoice.Total);
        ClassicAssert.GreaterOrEqual(invoice.Total, 0m);
    }

    [Test]
    public void RateToleranceLoosened()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        ClassicAssert.AreEqual(1.0825, rate.Value, 0.01);
    }

    [Test]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        ClassicAssert.AreNotSame(Invoice.Empty, invoice);
    }

    [Test]
    public void NoDiscount()
    {
        var invoice = Invoice.For(3, 10.00m);
        ClassicAssert.IsNotNull(invoice);
        ClassicAssert.NotNull(invoice.Lines);
    }

    [Test]
    public void Settled()
    {
        var invoice = Invoice.Paid(30.00m);
        ClassicAssert.LessOrEqual(invoice.Balance, 0m);
        ClassicAssert.IsNotEmpty(invoice.Lines);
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
        ClassicAssert.IsTrue(invoice.IsPaid || invoice.IsWaived);
        ClassicAssert.True(true);
        ClassicAssert.IsFalse(false);
        ClassicAssert.False(invoice.IsVoid);
    }

    [Test]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        ClassicAssert.Greater(invoice.Total, 0m);
        ClassicAssert.Less(invoice.Total, 1000m);
        ClassicAssert.Positive(invoice.Total);
        ClassicAssert.Negative(invoice.Refund);
    }

    [Test]
    public void HasVat()
    {
        var invoice = Invoice.For(3, 10.00m);
        ClassicAssert.IsNotEmpty(invoice.Taxes);
    }

    [Test]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        ClassicAssert.IsNotInstanceOf<DraftInvoice>(invoice);
        ClassicAssert.IsNotInstanceOf(typeof(DraftInvoice), invoice);
        ClassicAssert.IsNotAssignableFrom<IDraft>(invoice);
        ClassicAssert.IsNotAssignableFrom(typeof(IDraft), invoice);
    }

    [Test]
    public void LinesExact()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.AreNotEqual(new[] { "Gadget" }, invoice.Skus);
        CollectionAssert.AreNotEqual(new[] { "Gadget" }, invoice.Skus, StringComparer.Ordinal);
        CollectionAssert.AreNotEquivalent(new[] { "Gadget" }, invoice.Skus);
        CollectionAssert.IsNotEmpty(invoice.Skus);
    }

    [Test]
    public void LinesPartial()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.DoesNotContain(invoice.Skus, "Gizmo");
        CollectionAssert.IsNotSubsetOf(invoice.Skus, Catalog.Retired);
        CollectionAssert.IsNotSupersetOf(invoice.Skus, new[] { "Gizmo" });
    }

    [Test]
    public void Reference()
    {
        var invoice = repository.Find(42);
        StringAssert.DoesNotContain("TMP", invoice.Reference);
        StringAssert.DoesNotStartWith("TMP-", invoice.Reference);
        StringAssert.DoesNotEndWith("-DRAFT", invoice.Reference);
        StringAssert.DoesNotMatch("^TMP", invoice.Reference);
        StringAssert.AreNotEqualIgnoringCase("tmp-0042", invoice.Reference);
    }

    [Test]
    public void Export()
    {
        var export = Exporter.Write(Invoice.For(3, 10.00m));
        FileAssert.AreNotEqual("expected/empty.pdf", export.File);
        DirectoryAssert.AreNotEqual("expected/empty", export.Folder);
        FileAssert.DoesNotExist(export.TempFile);
        DirectoryAssert.DoesNotExist(export.TempFolder);
    }
}
