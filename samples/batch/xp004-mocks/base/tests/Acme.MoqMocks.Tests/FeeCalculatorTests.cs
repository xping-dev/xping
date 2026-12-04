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
        var calculator = new FeeCalculator(TaxTable.Default);

        var fee = calculator.Calculate(new Order(100m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void Calculate_AppliesTheDiscount()
    {
        var calculator = new FeeCalculator(TaxTable.Default) { Discount = 0.10m };

        Assert.Equal(90m, calculator.Calculate(new Order(100m)));
    }

    [Fact]
    public void Rates_ComeFromTheTable()
    {
        var table = TaxTable.Default;

        Assert.Equal(0.2m, table.Rate);
    }

    [Fact]
    public async Task Gateway_ChargesTheFee()
    {
        var gateway = new FakeGateway("stripe");

        Assert.True(await gateway.ChargeAsync(10m));
    }
}
