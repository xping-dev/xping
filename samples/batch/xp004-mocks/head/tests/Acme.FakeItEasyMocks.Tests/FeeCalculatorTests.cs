using System;
using FakeItEasy;
using Xunit;

namespace Acme.FakeItEasyMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var calculator = A.Fake<IFeeCalculator>();
        A.CallTo(() => calculator.Calculate(A<Order>._)).Returns(42.50m);
        A.CallTo(() => calculator.Rate).ReturnsLazily(() => 0.2m);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
        A.CallTo(() => calculator.Calculate(A<Order>.Ignored)).MustHaveHappened();
    }

    [Fact]
    public void Calculate_OverTheRealCalculator()
    {
        var calculator = A.Fake<FeeCalculator>(o => o.CallsBaseMethods());
        var wrapped = A.Fake<IFeeCalculator>(o => o.Wrapping(new FeeCalculator(TaxTable.Default)));

        Assert.Equal(calculator.Calculate(new Order(100m)), wrapped.Calculate(new Order(100m)));
    }

    [Fact]
    public void Gateway_ChargesTheFee()
    {
        var fake = new Fake<IPaymentGateway>();
        fake.CallsTo(g => g.NextId()).ReturnsNextFromSequence(1, 2);
        A.CallTo(() => fake.FakedObject.Refund(A<decimal>._)).Throws<InvalidOperationException>();
        A.CallTo(() => fake.FakedObject.Log(A<string>._)).DoesNothing();
        A.CallTo(() => fake.FakedObject.Charge(A<decimal>._)).Invokes(() => { }).Returns(true);

        Assert.True(fake.FakedObject.Charge(10m));
    }

    [Fact]
    public void Calculate_RunsTheRealCalculation()
    {
        var calculator = A.Fake<FeeCalculator>();
        A.CallTo(() => calculator.Calculate(A<Order>._)).CallsBaseMethod();

        Assert.Equal(90m, calculator.Calculate(new Order(100m)));
    }
}
