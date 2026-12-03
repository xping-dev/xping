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
        Assert.That(invoice.Total, Is.EqualTo(30.00m));
        Assert.That(invoice.Total, Is.EqualTo(30.00m), "three widgets");
    }

    [Test]
    public void RateWithin()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        Assert.That(rate.Value, Is.EqualTo(1.0825).Within(0.0001));
    }

    [Test]
    public void CustomerExact()
    {
        var invoice = Invoice.For("ACME Corp");
        Assert.That(invoice.Customer, Is.EqualTo("ACME Corp"));
        Assert.That(invoice.Notes, Is.EqualTo("Paid in full"));
        Assert.That(invoice.Skus, Is.EqualTo(Expected.Skus).AsCollection);
        Assert.That(invoice.Lines, Is.EqualTo(Expected.Lines).Using(new LineComparer()));
    }

    [Test]
    public void SameAndEquivalent()
    {
        var invoice = repository.Find(42);
        Assert.That(invoice, Is.SameAs(repository.Find(42)));
        Assert.That(invoice.Skus, Is.EquivalentTo(new[] { "Gadget", "Widget" }));
    }

    [Test]
    public void NullZeroNaNEmpty()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.That(invoice.Discount, Is.Null);
        Assert.That(invoice.Balance, Is.Zero);
        Assert.That(invoice.Spread, Is.NaN);
        Assert.That(invoice.Credits, Is.Empty);
    }

    [Test]
    public void Counts()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.That(invoice.Lines, Has.Count.EqualTo(2));
        Assert.That(invoice.Skus, Has.Length.EqualTo(2));
        Assert.That(invoice.Lines, Has.Exactly(2).Items);
        Assert.That(invoice.Lines.Count, Is.EqualTo(2));
        Assert.That(invoice.Credits, Has.Count.Zero);
    }

    [Test]
    public void Conditions()
    {
        var invoice = Invoice.Paid(30.00m);
        Assert.That(invoice.IsPaid, Is.True);
        Assert.That(invoice.IsOverdue, Is.False);
        Assert.That(invoice.Total > 10m, Is.True);
        Assert.That(() => invoice.IsSent, Is.True);
    }

    [Test]
    public void Bounds()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total, Is.GreaterThan(29.99m));
        Assert.That(invoice.Total, Is.AtLeast(30m));
        Assert.That(invoice.Total, Is.GreaterThanOrEqualTo(30m).And.LessThanOrEqualTo(30m));
        Assert.That(invoice.Total, Is.LessThan(30.01m));
        Assert.That(invoice.Total, Is.AtMost(30m));
        Assert.That(invoice.Total, Is.InRange(29.99m, 30.01m));
        Assert.That(invoice.Total, Is.Positive);
        Assert.That(invoice.Refund, Is.Negative);
    }

    [Test]
    public void Partial()
    {
        var invoice = repository.Find(42);
        Assert.That(invoice.Skus, Does.Contain("Widget"));
        Assert.That(invoice.Skus, Contains.Item("Widget"));
        Assert.That(invoice.Reference, Contains.Substring("0042"));
        Assert.That(invoice.Skus, Has.Member("Widget"));
        Assert.That(invoice.Reference, Does.StartWith("INV-").And.EndWith("42"));
        Assert.That(invoice.Reference, Does.Match("^INV-[0-9]{4}$"));
        Assert.That(invoice.Customer, Is.EqualTo("acme corp").IgnoreCase);
        Assert.That(invoice.Notes, Is.EqualTo("Paidinfull").IgnoreWhiteSpace);
    }

    [Test]
    public void Collections()
    {
        var invoice = Invoice.For("Widget", "Gadget");
        Assert.That(invoice.Skus, Is.SubsetOf(Catalog.Skus));
        Assert.That(invoice.Skus, Is.SupersetOf(new[] { "Widget" }));
        Assert.That(invoice.Lines, Is.Ordered);
        Assert.That(invoice.Skus, Is.Unique);
        Assert.That(invoice.Prices, Has.All.GreaterThan(0m));
        Assert.That(invoice.Lines, Has.All.Not.Null);
        Assert.That(invoice.Prices, Has.Some.EqualTo(10.00m));
    }

    [Test]
    public void Types()
    {
        var invoice = repository.Find(42);
        Assert.That(invoice, Is.TypeOf<PaidInvoice>());
        Assert.That(invoice, Is.TypeOf(typeof(PaidInvoice)));
        Assert.That(invoice, Is.InstanceOf<PaidInvoice>());
        Assert.That(invoice, Is.AssignableFrom<PaidInvoice>());
    }

    [Test]
    public void Throwing()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(() => invoice.Pay(0m), Throws.TypeOf<InvalidOperationException>());
        Assert.That(() => invoice.Pay(0m), Throws.TypeOf<InvalidOperationException>().With.Message.EqualTo("Nothing to pay"));
        Assert.That(() => invoice.Pay(-1m), Throws.InstanceOf<ArgumentException>().With.Property("ParamName").EqualTo("amount"));
        Assert.That(() => invoice.Pay(-1m), Throws.ArgumentException);
        Assert.That(() => invoice.Assign(null), Throws.ArgumentNullException);
        Assert.That(() => invoice.Pay(0m), Throws.InvalidOperationException);
        Assert.That(() => invoice.Reflect(), Throws.TargetInvocationException);
        TestDelegate act = () => invoice.Pay(0m);
        Assert.That(act, Throws.TypeOf(typeof(InvalidOperationException)));
    }

    [Test]
    public void Combined()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total, Is.GreaterThan(0m) & Is.LessThan(100m));
        Assert.That(invoice.Lines, Has.Count.GreaterThan(1));
        Assert.That(invoice.Status, Is.EqualTo(Status.Open).After(500));
    }

    [Test]
    public void PropertyOfActual()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice, Has.Property("Total").EqualTo(30.00m));
    }

    [Test]
    public void Unrecognized()
    {
        var invoice = Invoice.For(3, 10.00m);
        Assert.That(invoice.Total, new EqualConstraint(30.00m));
        Assert.That(invoice.Lines, Is.Ordered.Descending);
        Assert.That(invoice.Lines, Has.No.Member(null));
    }
}
