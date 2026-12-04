using System;
using Xunit;

namespace Acme.ImportMocks.Tests;

// No `using Moq;`, `using NSubstitute;` or `using FakeItEasy;`: only FakeItEasy's calls are read.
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
