using Acme.Billing;
using Moq;
using Xunit;

namespace Acme.Billing.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_UsesTheStoredRate()
    {
        var repository = new InMemoryFeeRepository(rate: 0.05m);
        var calculator = new FeeCalculator(repository);

        var fee = calculator.Calculate(Order.WithAmount(850.00m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void Calculate_AppliesTheDiscount()
    {
        var calculator = new FeeCalculator(new InMemoryFeeRepository(rate: 0.05m), discount: 0.10m);

        var fee = calculator.Calculate(Order.WithAmount(850.00m));

        Assert.Equal(38.25m, fee);
    }
}
