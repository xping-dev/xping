using System;
using System.Threading.Tasks;
using NSubstitute;
using Xunit;

namespace Acme.NSubstituteMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var calculator = new FeeCalculator(TaxTable.Default);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
    }

    [Fact]
    public async Task Gateway_RefusesTheRefund()
    {
        var gateway = new FakeGateway { RefusesRefunds = true };

        await new PaymentService(gateway).RefundAsync(10m);

        Assert.Equal(0, gateway.Charges);
    }
}
