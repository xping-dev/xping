using System;
using FakeItEasy;
using Xunit;

namespace Acme.FakeItEasyMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var calculator = new FeeCalculator(TaxTable.Default);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
    }

    [Fact]
    public void Gateway_ChargesTheFee()
    {
        var gateway = new FakeGateway("stripe");

        Assert.True(gateway.Charge(10m));
    }
}
