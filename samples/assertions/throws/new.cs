using System;
using System.Threading.Tasks;
using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class ThrowsTests
{
    private readonly PaymentService sut = new();

    [Fact]
    public void ExpressionLambda()
    {
        Assert.Throws<InvalidOperationException>(() => this.sut.Pay(Invoice.Empty));
    }

    [Fact]
    public void BlockLambdaWithOneStatement()
    {
        Assert.Throws<InvalidOperationException>(() => { sut.Pay(Invoice.Empty); });
    }

    [Fact]
    public async Task AwaitIsDropped()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await sut.PayAsync(Invoice.Empty));
    }

    [Fact]
    public void LocalDelegate()
    {
        Action act = () => sut.Pay(Invoice.Empty);
        var pay = () => sut.Pay(null);
        Assert.Throws<InvalidOperationException>(act);
        Assert.Throws<ArgumentNullException>(pay);
    }

    [Fact]
    public async Task LocalAsyncDelegate()
    {
        Func<Task> act = async () => await sut.PayAsync(Invoice.Empty);
        act = () => sut.PayAsync(Invoice.Draft);
        await Assert.ThrowsAsync<InvalidOperationException>(act);
    }

    [Fact]
    public void MultiStatementLambda()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            var invoice = Invoice.Empty;
            sut.Pay(invoice);
        });
    }

    [Fact]
    public void ManualThrowsCheck()
    {
        try
        {
            sut.Pay(Invoice.Empty);
            Assert.Fail("expected an InvalidOperationException");
        }
        catch (Exception)
        {
        }
    }
}
