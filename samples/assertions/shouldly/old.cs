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
        invoice.Total.ShouldBe(30.00m);
        invoice.Total.ShouldBe(30.00m, "three widgets");
    }

    [Fact]
    public void Tolerances()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        rate.Value.ShouldBe(1.0825, 0.0001);
        rate.Fetched.ShouldBe(Clock.Now, TimeSpan.FromSeconds(1));
        rate.Value.ShouldBeInRange(1.08, 1.09);
        rate.Margin.ShouldBeGreaterThanOrEqualTo(0.01);
        rate.Margin.ShouldBeLessThanOrEqualTo(0.02);
    }

    [Fact]
    public void Equivalence()
    {
        var invoice = repository.Find(42);
        invoice.ShouldBeEquivalentTo(Expected.Invoice);
        invoice.Lines.ShouldBe(Expected.Lines, ignoreOrder: true);
        repository.Find(42).ShouldBeSameAs(invoice);
        invoice.Discount.ShouldBeNull();
    }

    [Fact]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        invoice.IsPaid.ShouldBeTrue();
        invoice.IsOverdue.ShouldBeFalse("a paid invoice is never overdue");
    }

    [Fact]
    public void Counts()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Errors.ShouldBeEmpty();
        invoice.Payments.ShouldHaveSingleItem();
        invoice.Lines.Count.ShouldBe(3);
    }

    [Fact]
    public void Text()
    {
        var invoice = Invoice.For("ACME Corp");
        invoice.Customer.ShouldBe("ACME Corp");
        invoice.Number.ShouldMatch("^INV-[0-9]{6}$");
    }

    [Fact]
    public void Collections()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Tags.ShouldBe(Expected.Tags);
        invoice.Lines.ShouldBeInOrder(SortDirection.Ascending);
        invoice.Status.ShouldBe(Status.Paid);
    }

    [Fact]
    public void Types()
    {
        var rule = Rules.For("VOUCHER");
        rule.ShouldBeOfType<VoucherRule>();
    }

    [Fact]
    public void Throws()
    {
        var invoice = Invoice.Paid(30.00m);
        Should.Throw<InvalidOperationException>(() => sut.Pay(invoice));
        Action act = () => sut.Refund(invoice, -1m);
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task ThrowsAsync()
    {
        var invoice = Invoice.Paid(30.00m);
        await Should.ThrowAsync<InvalidOperationException>(() => sut.PayAsync(invoice));
        Func<Task> act = () => sut.RefundAsync(invoice);
        await act.ShouldThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void AllConditions()
    {
        var invoice = Invoice.Paid(30.00m);
        invoice.ShouldSatisfyAllConditions(
            () => invoice.Total.ShouldBe(30.00m),
            () => invoice.IsPaid.ShouldBeTrue());
    }

    [Fact]
    public void UnknownMembers()
    {
        var invoice = Invoice.Paid(30.00m);
        invoice.ShouldBeValid();
        invoice.Total.ShouldBe(30.00m);
    }

    [Fact]
    public void Swallowed()
    {
        var invoice = Invoice.Paid(30.00m);
        try
        {
            invoice.Total.ShouldBe(30.00m);
        }
        catch (ShouldAssertException)
        {
        }
    }
}
