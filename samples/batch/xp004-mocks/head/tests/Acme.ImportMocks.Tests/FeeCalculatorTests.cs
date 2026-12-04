global using NSubstitute;
using System;
using Moq.Protected;
using Xunit;

namespace Acme.ImportMocks.Tests;

// A `using` of Moq's sub-namespace puts Moq in play; a `global using` in this file counts too.
public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var calculator = new Mock<IFeeCalculator>();
        calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
        var clock = Substitute.For<IClock>();
        clock.Now.Returns(DateTime.UnixEpoch);
        var table = A.Fake<ITaxTable>();
        A.CallTo(() => table.Rate).Returns(0.2m);

        Assert.Equal(42.50m, calculator.Object.Calculate(new Order(100m)));
    }
}
