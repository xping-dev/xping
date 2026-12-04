using System.Threading;
using System.Threading.Tasks;
using Xunit;

// The three frameworks share this file, so NUnit and MSTest are written without their usings: a
// `using NUnit.Framework` would make the xUnit `[Theory]` an NUnit one (Spec 012 §4.3).
namespace Acme.Billing.Tests;

public class XunitInvoiceTests
{
    [Fact(Timeout = 2000)]
    public async Task Totals() => await Invoices.TotalAsync();

    [Theory(Timeout = 5000)]
    [InlineData(3)]
    public async Task TotalsEachLine(int lines) => await Invoices.TotalAsync(lines);

    [Fact(Timeout = 0)]
    public async Task Rounds() => await Invoices.RoundAsync();

    [Fact(Timeout = Timeout.Infinite)]
    public async Task Discounts() => await Invoices.DiscountAsync();

    [Fact(Timeout = 2000), Timeout(2000)]
    public async Task Taxes() => await Invoices.TaxAsync();
}

[Timeout(30000)]
public class NunitInvoiceTests
{
    [Test]
    [Timeout(2000)]
    public void Totals() => Invoices.Total();

    [Test]
    [CancelAfter(0)]
    public async Task Refunds(CancellationToken token) => await Invoices.RefundAsync(token);

    [Test]
    [MaxTime(1000)]
    public void Rounds() => Invoices.Round();

    [Test]
    public void Discounts() => Invoices.Discount();
}

[TestClass]
public class MstestInvoiceTests
{
    [TestMethod]
    [Timeout(2000)]
    public void Totals() => Invoices.Total();

    [TestMethod]
    [Timeout(2000, CooperativeCancellation = true)]
    public async Task Refunds() => await Invoices.RefundAsync();

    [TestMethod]
    [Timeout(TestTimeout.Infinite)]
    public void Rounds() => Invoices.Round();

    [TestMethod]
    [Timeout(0)]
    public void Discounts() => Invoices.Discount();

    [TestMethod]
    [Timeout(Timeout.Infinite)]
    public void Taxes() => Invoices.Tax();
}
