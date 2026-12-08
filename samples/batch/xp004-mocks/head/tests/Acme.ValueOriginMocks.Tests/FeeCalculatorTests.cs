using System;
using Acme.Billing;
using FakeItEasy;
using FluentAssertions;
using Moq;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Acme.ValueOriginMocks.Tests;

public class FeeCalculatorTests
{
    private readonly Mock<IFeeCalculator> _calculator;

    public FeeCalculatorTests()
    {
        _calculator = new Mock<IFeeCalculator>();
    }

    [Fact]
    public void MockReturn_ThroughZeroOneAndTwoLocals()
    {
        var calc = new Mock<IFeeCalculator>();
        calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);

        Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
        var fee = calc.Object.Calculate(new Order(10m));
        Assert.Equal(42.50m, fee);
        var copy = fee;
        Assert.Equal(42.50m, copy);
    }

    [Fact]
    public void MockReturn_ThroughTheHandle()
    {
        var calc = new Mock<IFeeCalculator>();
        calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
        var handle = calc.Object;

        Assert.Equal(42.50m, handle.Calculate(new Order(10m)));
    }

    [Fact]
    public void MockReturn_OfAPropertySetupAndMockOf()
    {
        var rates = new Mock<IRateTable>();
        rates.SetupGet(r => r.Vat).Returns(0.19m);
        var table = Mock.Of<IRateTable>(t => t.Vat == 0.07m && t.Inner.Rate == 2m);

        Assert.Equal(0.19m, rates.Object.Vat);
        Assert.Equal(0.07m, table.Vat);
        Assert.Equal(2m, table.Inner.Rate);
    }

    [Fact]
    public void ASubstituteAssertedThroughFluentAssertions()
    {
        var sub = Substitute.For<IFeeCalculator>();
        sub.Calculate(Arg.Any<Order>()).Returns(42.50m);

        sub.Calculate(new Order(10m)).Should().Be(42.50m);
    }

    [Fact]
    public void NoSetupForTheMember_IsUnknown()
    {
        var full = new Mock<IFeeCalculator>();
        full.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(1m);
        var partial = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
        partial.Setup(c => c.DiscountFor(It.IsAny<Order>())).Returns(0.10m);

        Assert.Equal(0m, full.Object.Surcharge(new Order(10m)));
        Assert.Equal(42.50m, partial.Object.Calculate(new Order(10m)));
    }

    [Fact]
    public void APropertyAndAMethodOnAMockReturn()
    {
        var repo = Substitute.For<IOrderRepository>();
        repo.Find(Arg.Any<int>()).Returns(new Order(10m));

        var order = repo.Find(1);

        Assert.Equal(10m, order.Total);
        Assert.Equal(11.90m, order.TotalWithTax());
    }

    [Fact]
    public void AMockLocalReassignedToARealObject_IsUnknown()
    {
        IFeeCalculator calc = Substitute.For<IFeeCalculator>();
        calc.Calculate(Arg.Any<Order>()).Returns(1m);
        calc = new FeeCalculator(TaxTable.Default);

        Assert.Equal(42.50m, calc.Calculate(new Order(10m)));
    }

    [Fact]
    public void APartialMockSetUpAfterTheCall_IsUnknown_AndBeforeIt_IsAMockReturn()
    {
        var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
        var before = calc.Object.Calculate(new Order(10m));
        calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
        var after = calc.Object.Calculate(new Order(10m));

        Assert.Equal(40m, before);
        Assert.Equal(42.50m, after);
    }

    [Fact]
    public void APartialMockWithAnArgumentSpecificSetupOrAnotherOverload_IsUnknown()
    {
        var calc = Substitute.ForPartsOf<FeeCalculator>(TaxTable.Default);
        var order = new Order(10m);
        calc.Calculate(order).Returns(42.50m);
        calc.Configure().Round(Arg.Any<decimal>()).Returns(1m);

        Assert.Equal(42.50m, calc.Calculate(order));
        Assert.Equal(1m, calc.Round(1.234m, 2));
    }

    [Fact]
    public void APartialMockSetUpInAHelperCalledAfterTheCall_IsUnknown()
    {
        var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
        var fee = calc.Object.Calculate(new Order(10m));
        ArrangePartial(calc, 42.50m);

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void ASetupInASameFileHelper()
    {
        var calc = new Mock<IFeeCalculator>();
        ArrangeCalculator(calc, 42.50m);

        Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
    }

    [Fact]
    public void AMockFieldAssignedInTheConstructorAndSetUpAfterTheCall_IsUnknown()
    {
        var fee = _calculator.Object.Calculate(new Order(10m));
        _calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void WhenDoAndThrowsSetups_AreUnknown()
    {
        var calc = Substitute.For<IFeeCalculator>();
        calc.When(c => c.Calculate(Arg.Any<Order>())).Do(_ => { });
        calc.Round(Arg.Any<decimal>()).Throws(new InvalidOperationException());

        Assert.Equal(0m, calc.Calculate(new Order(10m)));
        Assert.Equal(0m, calc.Round(1m));
    }

    [Fact]
    public void ADependencyMock_GivesRealCall()
    {
        var repo = A.Fake<IOrderRepository>();
        A.CallTo(() => repo.Find(A<int>.Ignored)).Returns(new Order(10m));
        var calc = new FeeCalculator(repo);

        var fee = calc.Calculate(new Order(10m));

        Assert.Equal(42.50m, fee);
    }

    [Fact]
    public void ACountSubjectOnAMockReturn()
    {
        var repo = Substitute.For<IOrderRepository>();
        repo.All().Returns(new[] { new Order(1m), new Order(2m) });

        Assert.Equal(2, repo.All().Length);
    }

    [Fact]
    public void ThrowsAndCallsAssertions_HaveNoValueOrigin()
    {
        var gateway = new Mock<IPriceGateway>();
        var publisher = new PricePublisher(gateway.Object);

        Assert.Throws<ArgumentNullException>(() => publisher.Publish(null!));
        gateway.Verify(g => g.Send(It.IsAny<Price>()), Times.Never());
    }

    private static void ArrangeCalculator(Mock<IFeeCalculator> calculator, decimal fee) =>
        calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(fee);

    private static void ArrangePartial(Mock<FeeCalculator> calculator, decimal fee) =>
        calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(fee);
}
