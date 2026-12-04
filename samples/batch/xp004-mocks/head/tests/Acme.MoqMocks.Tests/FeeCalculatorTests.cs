using System;
using System.Threading.Tasks;
using Moq;
using Xunit;

namespace Acme.MoqMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var calculator = new Mock<IFeeCalculator>();
        calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
        calculator.Setup(c => c.Inner.Rate).Returns(0.2m);

        var fee = calculator.Object.Calculate(new Order(100m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void Calculate_AppliesTheDiscount()
    {
        var discount = 0.10m;
        var calculator = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
        calculator.Setup(c => c.DiscountFor(It.IsAny<Order>())).Returns(discount);

        Assert.Equal(90m, calculator.Object.Calculate(new Order(100m)));
    }

    [Fact]
    public void Calculate_RoundsTheFee()
    {
        var calculator = new Mock<FeeCalculator>(TaxTable.Default);
        calculator.CallBase = true;

        Assert.Equal(90m, calculator.Object.Calculate(new Order(100m)));
    }

    [Fact]
    public void Rates_ComeFromTheTable()
    {
        var table = Mock.Of<ITaxTable>(t => t.Rate == 0.2m && t.Inner.Limit == 5);
        var empty = Mock.Of<ITaxTable>();

        Assert.Equal(0.2m, table.Rate);
        Assert.NotNull(empty);
    }

    [Fact]
    public void Rates_DependOnTheCountry()
    {
        var table = Mock.Of<ITaxTable>();
        Mock.Get(table).Setup(t => t.RateFor("PL")).Returns(0.23m);

        Assert.Equal(0.23m, table.RateFor("PL"));
    }

    [Fact]
    public void Calculate_WithARepositoryMock()
    {
        var repository = new MockRepository(MockBehavior.Strict);
        var calculator = repository.Create<IFeeCalculator>();

        Assert.NotNull(calculator.Object);
    }

    [Fact]
    public async Task Gateway_ChargesTheFee()
    {
        var gateway = new Mock<IPaymentGateway>();
        gateway.SetupGet(g => g.Name).Returns("stripe");
        gateway.SetupSequence(g => g.NextId()).Returns(1).Returns(2);
        gateway.SetupProperty(g => g.Retries, 3);
        gateway.Setup(g => g.Fee(It.IsAny<decimal>())).Returns((decimal amount) => amount * 0.01m);
        gateway.Setup(g => g.ChargeAsync(It.IsAny<decimal>())).ReturnsAsync(true);
        gateway.Setup(g => g.Refund(It.IsAny<decimal>())).Throws<InvalidOperationException>();
        gateway.Setup(g => g.RefundAsync(It.IsAny<decimal>())).ThrowsAsync(new TimeoutException());
        gateway.Setup(g => g.Log(It.IsAny<string>())).Callback(() => { }).Returns(true).Verifiable();
        gateway.SetupSet(g => g.Retries = 5);

        Assert.True(await gateway.Object.ChargeAsync(10m));
    }

    [Fact]
    public void Calculate_RunsTheRealCalculation()
    {
        var calculator = new Mock<FeeCalculator>(TaxTable.Default);
        calculator.Setup(c => c.Calculate(It.IsAny<Order>())).CallBase();

        Assert.Equal(90m, calculator.Object.Calculate(new Order(100m)));
    }
}
