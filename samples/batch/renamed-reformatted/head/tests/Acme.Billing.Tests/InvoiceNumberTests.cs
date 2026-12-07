using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class InvoiceNumberTests
{
    [Fact]
    public void Next_ReturnsTheFollowingNumber()
    {
        var gen = new InvoiceNumberGenerator(
            prefix: "INV");
        var last = gen.Next();
        var next =
            gen.Next();

        Assert.Equal(
            last.Sequence + 1,
            next.Sequence);
    }

    [Fact]
    public void Format_PadsTheSequenceToSixDigits()
    {
        var clock = new FixedClock(2026, 11, 30);
        var generator = new InvoiceNumberGenerator(prefix: "INV");

        var number = generator.Next();

        Assert.Equal("INV-000001", number.ToString());
    }
}
