using System.Collections.Generic;
using Acme.Billing;
using Xunit;
using static Xunit.Assert;
using static Acme.Testing.Assert;
using XAssert = Xunit.Assert;

namespace Acme.Billing.Tests;

public class ImportTests
{
    [Fact]
    public void UsingStatic()
    {
        var invoice = Invoices.Last;
        Equal(30.00m, invoice.Total);
        NotNull(invoice.Customer);
    }

    [Fact]
    public void Alias()
    {
        var invoice = Invoices.Last;
        XAssert.Equal(30.00m, invoice.Total);
        Xunit.Assert.Equal("INV-0042", invoice.Reference);
        global::Xunit.Assert.Equal("EUR", invoice.Currency);
    }

    [Fact]
    public void ASameFileMethodShadowsTheImport()
    {
        var invoice = Invoices.Last;
        var line = Single(invoice.Lines);
        Equal(10.00m, line.Price);
    }

    [Fact]
    public void AnUnimportedNameIsNotRouted()
    {
        var invoice = Invoices.Last;
        SeedAsync(invoice);
        Equal(30.00m, invoice.Total);
    }

    [Fact]
    public void MoqWithoutItsUsing()
    {
        var gateway = new Mock<IPaymentGateway>();
        new PaymentService(gateway.Object).Pay(Invoices.Last);
        gateway.Verify(g => g.Charge(It.IsAny<decimal>()), Times.Never());
    }

    private static Line Single(IEnumerable<Line> lines) => lines.First();
}
