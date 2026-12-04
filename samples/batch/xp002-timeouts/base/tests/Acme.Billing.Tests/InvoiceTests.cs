using System.Threading;
using System.Threading.Tasks;
using Xunit;

// The three frameworks share this file, so NUnit and MSTest are written without their usings: a
// `using NUnit.Framework` would make the xUnit `[Theory]` an NUnit one (Spec 012 §4.3).
namespace Acme.Billing.Tests;

public class XunitInvoiceTests
{
    [Fact(Timeout = 250)]
    public async Task Totals() => await Invoices.TotalAsync();

    [Theory(Timeout = 500)]
    [InlineData(3)]
    public async Task TotalsEachLine(int lines) => await Invoices.TotalAsync(lines);

    [Fact(Timeout = 1000)]
    public async Task Rounds() => await Invoices.RoundAsync();

    [Fact(Timeout = 1000)]
    public async Task Discounts() => await Invoices.DiscountAsync();

    [Fact(Timeout = 250), Timeout(250)]
    public async Task Taxes() => await Invoices.TaxAsync();
}

[Timeout(5000)]
public class NunitInvoiceTests
{
    [Test]
    [Timeout(250)]
    public void Totals() => Invoices.Total();

    [Test]
    [CancelAfter(250)]
    public async Task Refunds(CancellationToken token) => await Invoices.RefundAsync(token);

    [Test]
    [MaxTime(100)]
    public void Rounds() => Invoices.Round();

    [Test]
    public void Discounts() => Invoices.Discount();
}

[TestClass]
public class MstestInvoiceTests
{
    [TestMethod]
    [Timeout(250)]
    public void Totals() => Invoices.Total();

    [TestMethod]
    [Timeout(250, CooperativeCancellation = true)]
    public async Task Refunds() => await Invoices.RefundAsync();

    [TestMethod]
    [Timeout(250)]
    public void Rounds() => Invoices.Round();

    [TestMethod]
    [Timeout(250)]
    public void Discounts() => Invoices.Discount();

    [TestMethod]
    [Timeout(250)]
    public void Taxes() => Invoices.Tax();
}
