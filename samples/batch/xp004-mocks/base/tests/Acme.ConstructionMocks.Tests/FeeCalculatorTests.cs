using System;
using Moq;
using Xunit;

namespace Acme.ConstructionMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_RoundsTheFee()
    {
        var calculator = new FeeCalculator(new InMemoryFeeRepository(TaxTable.Default)) { Rounding = 2 };
        FeeCalculator typed = new(TaxTable.Default);
        calculator.Pay(new(10m));

        Assert.Equal(typed.Rounding, calculator.Rounding);
    }

    [Fact]
    public void Calculate_ThroughTheMock()
    {
        IFeeCalculator sut = new FeeCalculator(TaxTable.Default);

        Assert.Equal(0m, sut.Calculate(new Order(100m)));
    }
}

public class TaxTableTests
{
    private readonly TaxTable _systemUnderTest = TaxTable.Load();

    [Fact]
    public void Rate_IsTwentyPercent() => Assert.Equal(0.2m, _systemUnderTest.Rate);
}
