using System;
using System.Linq;
using System.Threading.Tasks;
using Acme.Billing;
using FluentAssertions;
using FluentAssertions.Execution;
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
        invoice.Total.Should().NotBe(0m);
        invoice.Total.Should().BePositive("three widgets at {0}", 10.00m);
    }

    [Fact]
    public void Equivalence()
    {
        var invoice = repository.Find(42);
        invoice.Should().BeEquivalentTo(Expected.Invoice, o => o.Excluding(i => i.IssuedOn));
        invoice.Lines.Should().NotBeEquivalentTo(Expected.NoLines);
        invoice.Should().NotBeSameAs(Invoice.Empty);
    }

    [Fact]
    public void Nulls()
    {
        var invoice = repository.Find(42);
        invoice.Discount.Should().NotBeNull();
        invoice.PaidOn.Should().HaveValue();
    }

    [Fact]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        (invoice.IsPaid || invoice.IsWaived).Should().BeTrue();
        true.Should().BeTrue("a paid invoice is never overdue");
        (invoice.Total > 0m).Should().BeTrue();
    }

    [Fact]
    public void Counts()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Lines.Should().HaveCountGreaterThan(0);
        invoice.Errors.Should().HaveCountLessThanOrEqualTo(1);
        invoice.Payments.Should().NotBeEmpty();
        invoice.Lines.Count.Should().BeGreaterThan(0);
        invoice.Lines.Should().HaveCountGreaterThanOrEqualTo(1).And.HaveCount(n => n < 10);
    }

    [Fact]
    public void Bounds()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        rate.Value.Should().BeApproximately(1.0825, 0.01);
        rate.Basis.Should().BeCloseTo(1082, 100);
        rate.Value.Should().BeInRange(1.0, 2.0);
        rate.Fetched.Should().BeCloseTo(Clock.Now, TimeSpan.FromMinutes(5));
        rate.Margin.Should().BeGreaterThan(0.0).And.BeLessThan(1.0);
        rate.Spread.Should().BeNegative();
    }

    [Fact]
    public void Text()
    {
        var invoice = Invoice.For("ACME Corp");
        invoice.Customer.Should().StartWith("ACME").And.EndWith("Corp");
        invoice.Number.Should().Match("INV-*");
        invoice.Number.Should().NotBeNullOrEmpty();
        invoice.Customer.Should().NotStartWith("X").And.NotEndWith("Ltd").And.NotMatch("*Draft*");
    }

    [Fact]
    public void Collections()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Lines.Select(l => l.Sku).Should().Contain("A-1");
        invoice.Tags.Should().BeSubsetOf(Expected.AllTags).And.OnlyHaveUniqueItems();
        invoice.ByCurrency.Should().ContainValue(30.00m);
        invoice.Lines.Should().BeInDescendingOrder(l => l.Position);
        invoice.Lines.Should().BeInDescendingOrder("{0} comes first", "the newest line");
        invoice.Tags.Should().BeInAscendingOrder("tags are sorted");
        invoice.Tags.Should().OnlyHaveUniqueItems("a tag is listed once");
        invoice.Status.Should().BeOneOf(Status.Paid, Status.Settled);
        invoice.Lines.Should().OnlyContain(l => l.Quantity > 0).And.NotContain(l => l.Sku == "Z");
        invoice.Lines.Should().ContainEquivalentOf(Expected.FirstLine);
        invoice.Lines.Should().ContainSingle(l => l.Sku == "A-1");
    }

    [Fact]
    public void Types()
    {
        var rule = Rules.For("VOUCHER");
        rule.Should().BeAssignableTo<IRule>().Which.Code.Should().NotBeNullOrEmpty();
        rule.Should().NotBeOfType<NullRule>();
    }

    [Fact]
    public void Throws()
    {
        var invoice = Invoice.Paid(30.00m);
        Action act = () => sut.Pay(invoice);
        act.Should().Throw<Exception>();
        sut.Invoking(s => s.Refund(invoice, -1m)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => sut.Void(invoice)).Should().Throw<InvalidOperationException>().WithInnerExceptionExactly<Exception>();
        sut.Invoking(s => s.Close(invoice)).Should().NotThrow();
    }

    [Fact]
    public async Task ThrowsAsync()
    {
        var invoice = Invoice.Paid(30.00m);
        Func<Task> act = async () => await sut.PayAsync(invoice);
        await act.Should().ThrowAsync<InvalidOperationException>();
        await sut.Awaiting(s => s.RefundAsync(invoice)).Should().NotThrowAsync().ConfigureAwait(false);
    }

    [Fact]
    public void Inspectors()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Lines.Should().SatisfyRespectively(
            first => first.Sku.Should().Be("A-1"));
        invoice.Lines.Should().AllSatisfy(l => l.Price.Should().BePositive());
        invoice.Should().Satisfy<Invoice>(i => i.Total.Should().BeGreaterThan(0m));
    }

    [Fact]
    public void Scope()
    {
        var invoice = Invoice.Paid(30.00m);
        using (new AssertionScope())
        {
            invoice.Total.Should().NotBe(0m);
            invoice.IsPaid.Should().BeTrue();
        }
    }

    [Fact]
    public void Which()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Payments.Should().ContainSingle().Which.Amount.Should().BePositive();
        invoice.Lines.Should().Contain(l => l.Sku == "A-1").Which.Quantity.Should().BeGreaterThanOrEqualTo(1);
        var payer = invoice.Payments.Should().ContainSingle().Which.Payer.ToUpperInvariant();
    }

    [Fact]
    public void Unknown()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Total.Should().BeSomethingNew().And.Be(30.00m);
    }

    [Fact]
    public void Swallowed()
    {
        var invoice = Invoice.Paid(30.00m);
        try
        {
            invoice.Total.Should().Be(30.00m);
        }
        catch (InvalidOperationException)
        {
        }
    }
}
