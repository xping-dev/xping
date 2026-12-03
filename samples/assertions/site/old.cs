using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Acme.Billing;
using Xunit;
using Xunit.Sdk;

namespace Acme.Billing.Tests;

public class SiteTests
{
    private readonly PaymentService sut = new();

    [Fact]
    public async Task Loops()
    {
        var invoices = Invoices.All;
        Assert.Equal(3, invoices.Count);
        Assert.True(invoices[0].IsPaid);
        Assert.True(invoices[1].IsPaid);
        Assert.True(invoices[2].IsPaid);
        Assert.True(Invoices.Archived[0].IsPaid);
        Assert.True(await Invoices.StreamAsync().AnyAsync());
    }

    [Fact]
    public void PerElement()
    {
        var invoices = Invoices.All;
        Assert.True(invoices[0].Total > 0);
        Assert.True(invoices[1].Total > 0);
    }

    [Fact]
    public void HelperCalledInALoop()
    {
        var invoices = Invoices.All;
        AssertPaid(invoices[0]);
    }

    [Fact]
    public void Swallowed()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.IsPaid);
        Assert.Equal(30.00m, invoice.Total);
        Assert.Equal("INV-0042", invoice.Reference);
    }

    [Fact]
    public void NotSwallowed()
    {
        var invoice = Invoices.Last;
        Assert.True(invoice.IsPaid);
        Assert.Equal(30.00m, invoice.Total);
        Assert.Equal("INV-0042", invoice.Reference);
        Assert.Equal(EUR, invoice.Currency);
        Assert.Empty(invoice.Credits);
    }

    private static void AssertPaid(Invoice invoice) => Assert.True(invoice.IsPaid);

    private const string EUR = "EUR";
}
