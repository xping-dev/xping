using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class InvoiceNumberTests
{
    [Fact]
    public void Next_AfterLast_Increments()
    {
        var generator = new InvoiceNumberGenerator(prefix: "INV");
        var last = generator.Next();
        var next = generator.Next();
        Assert.Equal(last.Sequence + 1, next.Sequence);
    }

    [Fact]
    public void Format_PadsToSixDigits()
    {
        var generator = new InvoiceNumberGenerator(prefix: "INV");

        var number = generator.Next();

        Assert.Equal("INV-000001", number.ToString());
    }
}
