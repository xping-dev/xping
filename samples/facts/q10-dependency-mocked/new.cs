using Acme.Billing;
using Moq;
using Xunit;

namespace Acme.Billing.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_UsesTheStoredRate()
    {
        var repository = new Mock<IFeeCalculatorRepository>();
        repository.Setup(r => r.RateFor(It.IsAny<Order>())).Returns(0.05m);
        var calculator = new FeeCalculator(repository.Object);

        var fee = calculator.Calculate(Order.WithAmount(850.00m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void Calculate_AppliesTheDiscount()
    {
        var calculator = new Mock<FeeCalculator>(new InMemoryFeeRepository(rate: 0.05m)) { CallBase = true };
        calculator.Setup(c => c.DiscountFor(It.IsAny<Order>())).Returns(0.10m);

        var fee = calculator.Object.Calculate(Order.WithAmount(850.00m));

        Assert.Equal(38.25m, fee);
    }
}
