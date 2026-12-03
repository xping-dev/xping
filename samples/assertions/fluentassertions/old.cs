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
        invoice.Total.Should().Be(30.00m);
        invoice.Total.Should().Be(30.00m, "three widgets at {0}", 10.00m);
    }

    [Fact]
    public void Equivalence()
    {
        var invoice = repository.Find(42);
        invoice.Should().BeEquivalentTo(Expected.Invoice);
        invoice.Lines.Should().BeEquivalentTo(Expected.Lines, o => o.WithStrictOrdering());
        invoice.Should().BeSameAs(repository.Find(42));
    }

    [Fact]
    public void Nulls()
    {
        var invoice = repository.Find(42);
        invoice.Discount.Should().BeNull();
        invoice.PaidOn.Should().HaveValue(Expected.PaidOn);
    }

    [Fact]
    public void Flags()
    {
        var invoice = Invoice.Paid(30.00m);
        invoice.IsPaid.Should().BeTrue();
        invoice.IsOverdue.Should().BeFalse("a paid invoice is never overdue");
        (invoice.Total == 30.00m).Should().BeTrue();
    }

    [Fact]
    public void Counts()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Lines.Should().HaveCount(3);
        invoice.Errors.Should().BeEmpty();
        invoice.Payments.Should().ContainSingle();
        invoice.Lines.Count.Should().Be(3);
        invoice.Lines.Should().HaveCountGreaterThan(2).And.HaveCountLessThan(4);
    }

    [Fact]
    public void Bounds()
    {
        var rate = RateTable.Fixed(1.0825).Today;
        rate.Value.Should().BeApproximately(1.0825, 0.0001);
        rate.Basis.Should().BeCloseTo(1082, 1);
        rate.Value.Should().BeInRange(1.08, 1.09);
        rate.Fetched.Should().BeCloseTo(Clock.Now, TimeSpan.FromSeconds(1));
        rate.Margin.Should().BeGreaterThanOrEqualTo(0.01).And.BeLessThanOrEqualTo(0.02);
    }

    [Fact]
    public void Text()
    {
        var invoice = Invoice.For("ACME Corp");
        invoice.Customer.Should().Be("ACME Corp");
        invoice.Number.Should().MatchRegex("^INV-[0-9]{6}$");
    }

    [Fact]
    public void Collections()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Lines.Select(l => l.Sku).Should().Equal("A-1", "B-2", "C-3");
        invoice.Tags.Should().Equal(Expected.Tags);
        invoice.ByCurrency.Should().ContainKey("EUR").WhoseValue.Should().Be(30.00m);
        invoice.Lines.Should().BeInAscendingOrder(l => l.Position);
        invoice.Status.Should().Be(Status.Paid);
    }

    [Fact]
    public void Types()
    {
        var rule = Rules.For("VOUCHER");
        rule.Should().BeOfType<VoucherRule>().Which.Code.Should().Be("VOUCHER");
        rule.Should().BeOfType(typeof(VoucherRule));
    }

    [Fact]
    public void Throws()
    {
        var invoice = Invoice.Paid(30.00m);
        Action act = () => sut.Pay(invoice);
        act.Should().ThrowExactly<InvalidOperationException>().WithMessage("Already paid");
        sut.Invoking(s => s.Refund(invoice, -1m)).Should().Throw<ArgumentOutOfRangeException>().Where(e => e.ParamName == "amount");
        FluentActions.Invoking(() => sut.Void(invoice)).Should().Throw<InvalidOperationException>().WithInnerException<TimeoutException>();
    }

    [Fact]
    public async Task ThrowsAsync()
    {
        var invoice = Invoice.Paid(30.00m);
        Func<Task> act = async () => await sut.PayAsync(invoice);
        await act.Should().ThrowExactlyAsync<InvalidOperationException>();
        await sut.Awaiting(s => s.RefundAsync(invoice)).Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    [Fact]
    public void Inspectors()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Lines.Should().SatisfyRespectively(
            first => first.Sku.Should().Be("A-1"),
            second => second.Sku.Should().Be("B-2"),
            third => third.Sku.Should().Be("C-3"));
        invoice.Lines.Should().AllSatisfy(l => l.Price.Should().Be(10.00m));
        invoice.Should().Satisfy<Invoice>(i => i.Total.Should().Be(30.00m));
    }

    [Fact]
    public void Scope()
    {
        var invoice = Invoice.Paid(30.00m);
        using (new AssertionScope())
        {
            invoice.Total.Should().Be(30.00m);
            invoice.IsPaid.Should().BeTrue();
        }
    }

    [Fact]
    public void Which()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Payments.Should().ContainSingle().Which.Amount.Should().Be(30.00m);
        invoice.Lines.Should().Contain(l => l.Sku == "A-1").Which.Quantity.Should().Be(1);
        var payer = invoice.Payments.Should().ContainSingle().Which.Payer.ToUpperInvariant();
    }

    [Fact]
    public void Unknown()
    {
        var invoice = Invoice.For(3, 10.00m);
        invoice.Total.Should().Be(30.00m).And.BeSomethingNew();
    }

    [Fact]
    public void Swallowed()
    {
        var invoice = Invoice.Paid(30.00m);
        try
        {
            invoice.Total.Should().Be(30.00m);
        }
        catch (XunitException)
        {
        }
    }
}
