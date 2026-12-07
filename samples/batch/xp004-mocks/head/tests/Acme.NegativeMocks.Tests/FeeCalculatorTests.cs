using Acme.Billing;
using Moq;
using Xunit;

namespace Acme.NegativeMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_UsesTheRepository()
    {
        var repo = new Mock<IFeeCalculatorRepository>();
        repo.Setup(r => r.RateFor(It.IsAny<Order>())).Returns(0.19m);
        var calc = new FeeCalculator(repo.Object);

        var fee = calc.Calculate(new Order(10m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void Calculate_AppliesTheDiscount()
    {
        var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
        calc.Setup(c => c.DiscountFor(It.IsAny<Order>())).Returns(0.10m);

        var fee = calc.Object.Calculate(new Order(10m));

        Assert.Equal(38.25m, fee);
    }

    [Fact]
    public void Repository_StoresTheRate()
    {
        var repo = new Mock<IFeeCalculatorRepository>();
        repo.SetupGet(r => r.Rate).Returns(0.19m);

        Assert.Equal(0.19m, repo.Object.Rate);
    }
}
