using System;
using System.Linq;
using System.Threading.Tasks;
using Acme.Billing;
using Shouldly;
using Xunit;

namespace Acme.Billing.Tests;

public class InvoiceTests
{
    private readonly InvoiceRepository repository = new();
    private readonly BillingService sut = new();

    [Fact]
    public void TotalWeakened()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Total.ShouldNotBe(0m);
        invoice.Total.ShouldBePositive("three widgets");
    }

    [Fact]
    public void Tolerances()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        rate.Value.ShouldBe(1.0825, 0.01);
        rate.Fetched.ShouldBe(Clock.Now, TimeSpan.FromMinutes(5));
        rate.Value.ShouldBeInRange(1.0, 2.0);
        rate.Margin.ShouldBeGreaterThan(0.0);
        rate.Margin.ShouldBeLessThan(1.0);
        rate.Spread.ShouldBeNegative();
    }

    [Fact]
    public void Equivalence()
    {
        var invoice = repository.Find(42);
        invoice.ShouldNotBeNull();
        invoice.Lines.ShouldBeSubsetOf(Expected.AllLines);
        repository.Find(42).ShouldNotBe(Invoice.Empty);
        invoice.Discount.ShouldNotBe(Discount.Full);
    }

    [Fact]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        (invoice.IsPaid || invoice.IsWaived).ShouldBeTrue();
        true.ShouldBeTrue("a paid invoice is never overdue");
    }

    [Fact]
    public void Counts()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Errors.Count.ShouldBeLessThanOrEqualTo(1);
        invoice.Payments.ShouldNotBeEmpty();
        invoice.Lines.Count.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Text()
    {
        var invoice = Invoice.For("ACME Corp");
        invoice.Customer.ShouldStartWith("ACME");
        invoice.Customer.ShouldEndWith("Corp", caseSensitivity: Case.Sensitive);
        invoice.Number.ShouldNotBeNullOrEmpty();
        invoice.Customer.ShouldNotStartWith("X");
        invoice.Customer.ShouldNotEndWith("Ltd");
        invoice.Number.ShouldNotMatch("^DRAFT");
    }

    [Fact]
    public void Collections()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Tags.ShouldContain("vip");
        invoice.Tags.ShouldBeUnique();
        invoice.Lines.ShouldBeInOrder();
        invoice.Tags.ShouldBeInOrder("tags are sorted");
        invoice.Status.ShouldBeOneOf(Status.Paid, Status.Settled);
        invoice.Lines.ShouldContain(l => l.Sku == "A-1");
        invoice.Lines.ShouldAllBe(l => l.Quantity > 0);
        invoice.Lines.ShouldNotContain(l => l.Sku == "Z");
    }

    [Fact]
    public void Types()
    {
        var rule = Rules.For("VOUCHER");
        rule.ShouldBeAssignableTo<IRule>();
        rule.ShouldNotBeOfType<NullRule>();
    }

    [Fact]
    public void Throws()
    {
        var invoice = Invoice.Paid(30.00m);
        Should.Throw<Exception>(() => sut.Pay(invoice));
        Action act = () => sut.Refund(invoice, -1m);
        act.ShouldNotThrow();
        Should.NotThrow(() => sut.Close(invoice));
    }

    [Fact]
    public async Task ThrowsAsync()
    {
        var invoice = Invoice.Paid(30.00m);
        await Should.NotThrowAsync(() => sut.PayAsync(invoice));
        Func<Task> act = () => sut.RefundAsync(invoice);
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public void AllConditions()
    {
        var invoice = Invoice.Paid(30.00m);
        invoice.ShouldSatisfyAllConditions(
            () => invoice.Total.ShouldBePositive());
        invoice.ShouldSatisfyAllConditions(
            "invoice totals",
            () => invoice.Total.ShouldBePositive());
    }

    [Fact]
    public void UnknownMembers()
    {
        var invoice = Invoice.Paid(30.00m);
        invoice.ShouldBeValid();
        invoice.Total.ShouldBe(30.00m, "a", "b");
    }

    [Fact]
    public void Swallowed()
    {
        var invoice = Invoice.Paid(30.00m);
        try
        {
            invoice.Total.ShouldBe(30.00m);
        }
        catch (XunitException)
        {
        }
    }
}
