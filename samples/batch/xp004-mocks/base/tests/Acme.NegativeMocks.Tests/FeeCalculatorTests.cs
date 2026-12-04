using Acme.Billing;
using Xunit;

namespace Acme.NegativeMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_UsesTheRepository()
    {
        var repo = new FeeCalculatorRepository();
        var calc = new FeeCalculator(repo);

        var fee = calc.Calculate(new Order(10m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void Calculate_AppliesTheDiscount()
    {
        var calc = new FeeCalculator(TaxTable.Default);

        var fee = calc.Calculate(new Order(10m));

        Assert.Equal(38.25m, fee);
    }

    [Fact]
    public void Repository_StoresTheRate()
    {
        var repo = new FeeCalculatorRepository();

        Assert.Equal(0.19m, repo.Rate);
    }
}
