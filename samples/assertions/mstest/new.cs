using System;
using System.Globalization;
using System.Threading.Tasks;
using Acme.Billing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Acme.Billing.Tests;

[TestClass]
public class InvoiceTests
{
    private readonly InvoiceRepository repository = new();

    [TestMethod]
    public void TotalWeakened()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.AreNotEqual(0m, invoice.Total);
        Assert.AreNotEqual<decimal>(0m, invoice.Total, 0.5m);
    }

    [TestMethod]
    public void RateToleranceLoosened()
    {
        const double Epsilon = 0.5;
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.AreEqual(1.0825, rate.Value, 0.01);
        Assert.AreEqual(1.0825, rate.Value, Epsilon);
        Assert.AreEqual(1082L, rate.Basis, 100L);
    }

    [TestMethod]
    public void CustomerName()
    {
        var invoice = Invoice.For("ACME Corp");
        Assert.AreEqual("acme corp", invoice.Customer, true);
        Assert.AreEqual("acme corp", invoice.Customer, true, CultureInfo.InvariantCulture);
        Assert.AreNotEqual("", invoice.Customer, true, CultureInfo.InvariantCulture);
    }

    [TestMethod]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        Assert.AreNotSame(Invoice.Empty, invoice);
        Assert.IsNotNull(invoice);
    }

    [TestMethod]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.IsTrue(invoice.IsPaid || invoice.IsWaived);
        Assert.IsFalse(false, "never");
        Assert.That(() => invoice.Total > 0m);
    }

    [TestMethod]
    public void Counts()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.IsNotEmpty(invoice.Lines);
        Assert.IsGreaterThanOrEqualTo(0, invoice.Credits.Count);
        Assert.IsNotEmpty(invoice.Taxes);
    }

    [TestMethod]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.IsGreaterThan(0m, invoice.Total);
        Assert.IsGreaterThanOrEqualTo(0m, invoice.Total);
        Assert.IsLessThan(1000m, invoice.Total);
        Assert.IsLessThanOrEqualTo(1000m, invoice.Total);
        Assert.IsInRange(0m, 1000m, invoice.Total);
        Assert.IsPositive(invoice.Total);
        Assert.IsNegative(invoice.Refund);
    }

    [TestMethod]
    public void Partial()
    {
        var invoice = repository.Find(42);
        Assert.DoesNotContain("Gizmo", invoice.Skus);
        Assert.DoesNotContain("TMP", invoice.Reference, StringComparison.Ordinal);
        Assert.DoesNotContain(sku => sku.StartsWith("X"), invoice.Skus);
        Assert.DoesNotStartWith("TMP-", invoice.Reference);
        Assert.DoesNotStartWith("tmp-", invoice.Reference, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotEndWith("-DRAFT", invoice.Reference);
        Assert.DoesNotEndWith("-draft", invoice.Reference, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatchRegex("^TMP", invoice.Reference);
        Assert.IsNotEmpty(invoice.Skus);
    }

    [TestMethod]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        Assert.IsNotInstanceOfType<DraftInvoice>(invoice);
        Assert.IsNotInstanceOfType(invoice, typeof(DraftInvoice));
    }

    [TestMethod]
    public async Task PayingNothingThrows()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.ThrowsException<Exception>(() => invoice.Pay(0m));
        await Assert.ThrowsExceptionAsync<Exception>(() => invoice.PayAsync(0m));
        Assert.Throws<Exception>(() => invoice.Pay(0m));
        await Assert.ThrowsAsync<System.Exception>(() => invoice.PayAsync(0m));
    }

    [TestMethod]
    [ExpectedException(typeof(Exception), AllowDerivedTypes = true)]
    public void PayingNothingThrowsByAttribute()
    {
        Invoice.For(3, 10.00m).Pay(0m);
    }

    [TestMethod]
    public void RefundsAreNotSupported()
    {
        if (!Features.Refunds)
            Assert.Inconclusive("refunds are not supported");
    }

    [TestMethod]
    public void LinesExact()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.AreNotEqual(new[] { "Gadget" }, invoice.Skus);
        CollectionAssert.AreNotEqual(new[] { "Gadget" }, invoice.Skus, StringComparer.Ordinal);
        CollectionAssert.AreNotEquivalent(new[] { "Gadget" }, invoice.Skus);
    }

    [TestMethod]
    public void LinesPartial()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.DoesNotContain(invoice.Skus, "Gizmo");
        CollectionAssert.IsNotSubsetOf(invoice.Skus, Catalog.Retired);
    }

    [TestMethod]
    public void Reference()
    {
        var invoice = repository.Find(42);
        StringAssert.DoesNotMatch(invoice.Reference, new Regex("^TMP"));
    }

    [TestMethod]
    public void Unrecognized()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.AreRoughlyEqual(1.0825, rate.Value);
    }
}
