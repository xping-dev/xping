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
        Assert.AreEqual(30.00m, invoice.Total);
        Assert.AreEqual<decimal>(30.00m, invoice.Total, "three widgets");
    }

    [TestMethod]
    public void RateToleranceLoosened()
    {
        const double Epsilon = 1e-4;
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.AreEqual(1.0825, rate.Value, 0.0001);
        Assert.AreEqual(1.0825, rate.Value, Epsilon);
        Assert.AreEqual(1082L, rate.Basis, 1L);
    }

    [TestMethod]
    public void CustomerName()
    {
        var invoice = Invoice.For("ACME Corp");
        Assert.AreEqual("ACME Corp", invoice.Customer, false);
        Assert.AreEqual("ACME Corp", invoice.Customer, false, CultureInfo.InvariantCulture);
        Assert.AreEqual(Expected.Customer, invoice.Owner, new CustomerComparer());
    }

    [TestMethod]
    public void FoundInvoiceIsTheSameInstance()
    {
        var invoice = repository.Find(42);
        Assert.AreSame(repository.Find(42), invoice);
        Assert.IsNull(invoice.Discount);
    }

    [TestMethod]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.IsTrue(invoice.IsPaid);
        Assert.IsFalse(invoice.IsOverdue, "a paid invoice is never overdue");
        Assert.That(() => invoice.Total == 30.00m);
    }

    [TestMethod]
    public void Counts()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.HasCount(2, invoice.Lines);
        Assert.IsEmpty(invoice.Credits);
        Assert.ContainsSingle(invoice.Taxes);
    }

    [TestMethod]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.IsGreaterThan(29.99m, invoice.Total);
        Assert.IsGreaterThanOrEqualTo(30m, invoice.Total);
        Assert.IsLessThan(30.01m, invoice.Total);
        Assert.IsLessThanOrEqualTo(30m, invoice.Total);
        Assert.IsInRange(29.99m, 30.01m, invoice.Total);
        Assert.IsPositive(invoice.Total);
        Assert.IsNegative(invoice.Refund);
    }

    [TestMethod]
    public void Partial()
    {
        var invoice = repository.Find(42);
        Assert.Contains("Widget", invoice.Skus);
        Assert.Contains("0042", invoice.Reference, StringComparison.Ordinal);
        Assert.Contains(sku => sku.StartsWith("W"), invoice.Skus);
        Assert.StartsWith("INV-", invoice.Reference);
        Assert.StartsWith("inv-", invoice.Reference, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("42", invoice.Reference);
        Assert.EndsWith("42", invoice.Reference, StringComparison.Ordinal);
        Assert.MatchesRegex("^INV-[0-9]{4}$", invoice.Reference);
        Assert.ContainsSingle(sku => sku == "Widget", invoice.Skus);
    }

    [TestMethod]
    public void TypeIsExact()
    {
        var invoice = repository.Find(42);
        Assert.IsInstanceOfType<PaidInvoice>(invoice);
        Assert.IsInstanceOfType(invoice, typeof(PaidInvoice));
    }

    [TestMethod]
    public async Task PayingNothingThrows()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.ThrowsException<InvalidOperationException>(() => invoice.Pay(0m));
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => invoice.PayAsync(0m));
        Assert.ThrowsExactly<InvalidOperationException>(() => invoice.Pay(0m));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => invoice.PayAsync(0m));
        Assert.Throws<InvalidOperationException>(() => invoice.Pay(0m));
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoice.PayAsync(0m));
    }

    [TestMethod]
    [ExpectedException(typeof(InvalidOperationException))]
    public void PayingNothingThrowsByAttribute()
    {
        Invoice.For(3, 10.00m).Pay(0m);
    }

    [TestMethod]
    public void RefundsAreNotSupported()
    {
        if (!Features.Refunds)
            Assert.Fail("refunds are not supported");
    }

    [TestMethod]
    public void LinesExact()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.AreEqual(new[] { "Widget", "Gadget" }, invoice.Skus);
        CollectionAssert.AreEqual(new[] { "Widget", "Gadget" }, invoice.Skus, StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(new[] { "Gadget", "Widget" }, invoice.Skus);
    }

    [TestMethod]
    public void LinesPartial()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        CollectionAssert.Contains(invoice.Skus, "Widget");
        CollectionAssert.IsSubsetOf(invoice.Skus, Catalog.Skus);
        CollectionAssert.AllItemsAreUnique(invoice.Skus);
        CollectionAssert.AllItemsAreNotNull(invoice.Lines);
        CollectionAssert.AllItemsAreInstancesOfType(invoice.Lines, typeof(Line));
    }

    [TestMethod]
    public void Reference()
    {
        var invoice = repository.Find(42);
        StringAssert.Contains(invoice.Reference, "0042");
        StringAssert.Contains(invoice.Reference, "0042", StringComparison.Ordinal);
        StringAssert.StartsWith(invoice.Reference, "INV-");
        StringAssert.StartsWith(invoice.Reference, "INV-", StringComparison.Ordinal);
        StringAssert.EndsWith(invoice.Reference, "42");
        StringAssert.EndsWith(invoice.Reference, "42", StringComparison.Ordinal);
        StringAssert.Matches(invoice.Reference, new Regex("^INV-[0-9]{4}$"));
    }

    [TestMethod]
    public void Unrecognized()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.AreRoughlyEqual(1.0825, rate.Value);
    }
}
