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
        for (var i = 0; i < invoices.Count; i++)
            Assert.True(invoices[i].IsPaid);
        foreach (var invoice in invoices)
            Assert.True(invoice.IsPaid);
        var index = 0;
        while (index < invoices.Count)
            Assert.True(invoices[index++].IsPaid);
        do
        {
            Assert.True(Invoices.Archived[0].IsPaid);
        }
        while (false);
        await foreach (var streamed in Invoices.StreamAsync())
            Assert.True(streamed.IsPaid);
    }

    [Fact]
    public void PerElement()
    {
        var invoices = Invoices.All;
        Assert.All(invoices, invoice => Assert.True(invoice.Total > 0));
        invoices.ForEach(invoice => Assert.True(invoice.Total > 0));
    }

    [Fact]
    public void HelperCalledInALoop()
    {
        foreach (var invoice in Invoices.All)
            AssertPaid(invoice);
    }

    [Fact]
    public void Swallowed()
    {
        var invoice = Invoices.Last;
        try
        {
            Assert.True(invoice.IsPaid);
        }
        catch
        {
        }

        try
        {
            Assert.Equal(30.00m, invoice.Total);
        }
        catch (Exception)
        {
        }

        try
        {
            Assert.Equal("INV-0042", invoice.Reference);
        }
        catch (XunitException e)
        {
            Console.WriteLine(e.Message);
        }
    }

    [Fact]
    public void NotSwallowed()
    {
        var invoice = Invoices.Last;
        try
        {
            Assert.True(invoice.IsPaid);
        }
        catch (Exception e) when (e is TimeoutException)
        {
        }

        try
        {
            Assert.Equal(30.00m, invoice.Total);
        }
        catch
        {
            throw;
        }

        try
        {
            Assert.Equal("INV-0042", invoice.Reference);
        }
        catch (Exception)
        {
            Assert.Fail("the reference check failed");
        }

        try
        {
            Assert.Equal(EUR, invoice.Currency);
        }
        catch (InvalidOperationException)
        {
        }

        try
        {
            Assert.Empty(invoice.Credits);
        }
        finally
        {
            Console.WriteLine("checked");
        }
    }

    private static void AssertPaid(Invoice invoice) => Assert.True(invoice.IsPaid);

    private const string EUR = "EUR";
}
