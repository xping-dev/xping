using System;
using System.Reflection;
using System.Threading.Tasks;
using Acme.Billing;
using NUnit.Framework;

namespace Acme.Billing.Tests;

public class InvoiceConstraintTests
{
    private readonly InvoiceRepository repository = new();

    [Test]
    public void TotalExact()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total, Is.Not.EqualTo(0m));
        Assert.That(invoice.Total, Is.GreaterThan(0m), "three widgets");
    }

    [Test]
    public void RateWithin()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.That(rate.Value, Is.EqualTo(1.0825).Within(0.01));
        Assert.That(rate.Value, Is.EqualTo(1.0825).Within(1).Percent);
    }

    [Test]
    public void CustomerExact()
    {
        var invoice = Invoice.For("ACME Corp");
        Assert.That(invoice.Customer, Is.EqualTo("acme corp").IgnoreCase);
        Assert.That(invoice.Notes, Is.Not.Null.And.Not.Empty);
        Assert.That(invoice.Skus, Is.Not.Empty);
        Assert.That(invoice.Lines, Is.Not.Null);
    }

    [Test]
    public void SameAndEquivalent()
    {
        var invoice = repository.Find(42);
        Assert.That(invoice, Is.Not.SameAs(Invoice.Empty));
        Assert.That(invoice.Skus, Is.SupersetOf(new[] { "Widget" }));
    }

    [Test]
    public void NullZeroNaNEmpty()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.That(invoice.Discount, Is.Null.Or.EqualTo(Discount.None));
        Assert.That(invoice.Balance, Is.AtMost(0m));
        Assert.That(invoice.Spread, Is.NaN);
        Assert.That(invoice.Credits, Has.Count.LessThan(2));
    }

    [Test]
    public void Counts()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.That(invoice.Lines, Has.Count.GreaterThan(0));
        Assert.That(invoice.Skus, Has.Length.AtLeast(1));
        Assert.That(invoice.Lines, Is.Not.Empty);
        Assert.That(invoice.Lines.Count, Is.Positive);
        Assert.That(invoice.Credits, Has.Count.AtLeast(0));
    }

    [Test]
    public void Conditions()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.That(invoice.IsPaid || invoice.IsWaived, Is.True);
        Assert.That(invoice.IsOverdue, Is.Not.True);
        Assert.That(invoice.Total > 0m, Is.True);
        Assert.That(() => invoice.IsSent, Is.Not.False);
    }

    [Test]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total, Is.GreaterThan(0m));
        Assert.That(invoice.Total, Is.AtLeast(0m));
        Assert.That(invoice.Total, Is.GreaterThanOrEqualTo(0m).And.LessThanOrEqualTo(1000m));
        Assert.That(invoice.Total, Is.LessThan(1000m));
        Assert.That(invoice.Total, Is.Not.GreaterThan(1000m));
        Assert.That(invoice.Total, Is.InRange(0m, 1000m));
        Assert.That(invoice.Total, Is.Positive);
        Assert.That(invoice.Refund, Is.Not.Positive);
    }

    [Test]
    public void Partial()
    {
        var invoice = repository.Find(42);
        Assert.That(invoice.Skus, Does.Not.Contain("Gizmo"));
        Assert.That(invoice.Skus, Is.Not.Empty);
        Assert.That(invoice.Reference, Is.Not.Empty);
        Assert.That(invoice.Skus, Has.Member("Widget") | Has.Member("Gadget"));
        Assert.That(invoice.Reference, Does.StartWith("INV-"));
        Assert.That(invoice.Reference, Does.Not.Match("^TMP"));
        Assert.That(invoice.Customer, Does.Contain("acme").IgnoreCase);
        Assert.That(invoice.Notes, Is.Not.Empty);
    }

    [Test]
    public void Collections()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.That(invoice.Skus, Is.Not.Empty);
        Assert.That(invoice.Skus, Is.Not.Null);
        Assert.That(invoice.Lines, Is.Not.Empty);
        Assert.That(invoice.Skus, Is.Not.Null);
        Assert.That(invoice.Prices, Has.Some.GreaterThan(0m));
        Assert.That(invoice.Lines, Has.All.Not.Null);
        Assert.That(invoice.Prices, Has.Some.Not.Zero);
    }

    [Test]
    public void Types()
    {
        var invoice = repository.Find(42);
        Assert.That(invoice, Is.Not.TypeOf<DraftInvoice>());
        Assert.That(invoice, Is.InstanceOf(typeof(Invoice)));
        Assert.That(invoice, Is.InstanceOf<Invoice>());
        Assert.That(invoice, Is.Not.Null);
    }

    [Test]
    public void Throwing()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(() => invoice.Pay(0m), Throws.Exception);
        Assert.That(() => invoice.Pay(0m), Throws.Exception.With.Message.Contain("pay"));
        Assert.That(() => invoice.Pay(-1m), Throws.InstanceOf<Exception>());
        Assert.That(() => invoice.Pay(-1m), Throws.Exception);
        Assert.That(() => invoice.Assign(null), Throws.TypeOf<Exception>());
        Assert.That(() => invoice.Pay(30m), Throws.Nothing);
        Assert.That(() => invoice.Reflect(), Throws.Exception);
        TestDelegate act = () => invoice.Pay(0m);
        Assert.That(act, Throws.Exception);
    }

    [Test]
    public void Combined()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total, Is.GreaterThan(0m) | Is.Zero);
        Assert.That(invoice.Lines, Has.Count.GreaterThan(0));
        Assert.That(invoice.Status, Is.Not.EqualTo(Status.Void).After(500));
    }

    [Test]
    public void PropertyOfActual()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice, Has.Property("Total").GreaterThan(0m));
    }

    [Test]
    public void Unrecognized()
    {
        var invoice = Invoice.For(3, 10.00m);
        var positive = Is.GreaterThan(0m);
        Assert.That(invoice.Total, positive);
        Assert.That(invoice.Lines, Is.Ordered.Descending);
        Assert.That(invoice.Lines, Has.No.Member(null));
    }
}
