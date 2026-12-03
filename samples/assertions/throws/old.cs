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
        Assert.Throws<InvalidOperationException>(() => sut.Pay(Invoice.Empty));
    }

    [Fact]
    public void BlockLambdaWithOneStatement()
    {
        Assert.Throws<InvalidOperationException>(() => sut.Pay(Invoice.Empty));
    }

    [Fact]
    public async Task AwaitIsDropped()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.PayAsync(Invoice.Empty));
    }

    [Fact]
    public void LocalDelegate()
    {
        Assert.Throws<InvalidOperationException>(() => sut.Pay(Invoice.Empty));
        Assert.Throws<ArgumentNullException>(() => sut.Pay(null));
    }

    [Fact]
    public async Task LocalAsyncDelegate()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.PayAsync(Invoice.Empty));
    }

    [Fact]
    public void MultiStatementLambda()
    {
        Assert.Throws<InvalidOperationException>(() => sut.Pay(Invoice.Empty));
    }

    [Fact]
    public void ManualThrowsCheck()
    {
        try
        {
            sut.Pay(Invoice.Empty);
            Assert.Fail("expected an InvalidOperationException");
        }
        catch (InvalidOperationException)
        {
        }
    }
}
