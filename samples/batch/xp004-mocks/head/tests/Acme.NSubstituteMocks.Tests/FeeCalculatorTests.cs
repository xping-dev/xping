using System;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Acme.NSubstituteMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var calculator = Substitute.For<IFeeCalculator>();
        calculator.Calculate(Arg.Any<Order>()).Returns(42.50m);
        calculator.Rate.Returns(0.2m);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
    }

    [Fact]
    public void Calculate_DescribesTheFee()
    {
        var calculator = Substitute.For<IFeeCalculator, IDisposable>();
        calculator.Calculate(default!).ReturnsForAnyArgs(1m);
        calculator.Describe().ReturnsNull();

        Assert.Null(calculator.Describe());
    }

    [Fact]
    public void Calculate_AppliesTheDiscount()
    {
        var calculator = Substitute.ForPartsOf<FeeCalculator>(TaxTable.Default);
        calculator.Configure().DiscountFor(Arg.Any<Order>()).Returns(0.10m);
        var forwarded = Substitute.ForTypeForwardingTo<IFeeCalculator, FeeCalculator>(TaxTable.Default);
        forwarded.Calculate(Arg.Any<Order>()).Returns(1m, 2m);
        forwarded.Describe().Returns(x => "described");

        Assert.Equal(90m, calculator.Calculate(new Order(100m)));
    }

    [Fact]
    public async Task Gateway_RefusesTheRefund()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        gateway.Refund(Arg.Any<decimal>()).Throws(new InvalidOperationException());
        gateway.RefundAsync(Arg.Any<decimal>()).ThrowsAsync(new TimeoutException());
        gateway.Charge(default).ThrowsForAnyArgs<TimeoutException>();
        gateway.When(g => g.Log(Arg.Any<string>())).Do(_ => { });
        gateway.WhenForAnyArgs(g => g.Log(null!)).Do(_ => { });

        await new PaymentService(gateway).RefundAsync(10m);

        await gateway.Received().ChargeAsync(10m);
    }
}
