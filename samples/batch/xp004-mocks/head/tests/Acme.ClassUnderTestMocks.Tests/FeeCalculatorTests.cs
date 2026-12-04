using Acme.Billing;
using Moq;
using Xunit;

namespace Acme.ClassUnderTestMocks.Tests;

public class FeeCalculatorTests
{
    private readonly IFeeCalculator _sut = new FeeCalculator(TaxTable.Default);

    [Fact]
    public void AFullMock_IsNameAlone()
    {
        var calc = new Mock<IFeeCalculator>();
        calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);

        Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
    }

    [Fact]
    public void APartialMock_IsNameAndActingCall()
    {
        var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };

        Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
    }

    [Fact]
    public void ADeclaredInterfaceMember_GetsTheName()
    {
        Assert.Equal(42.50m, _sut.Calculate(new Order(10m)));
    }

    [Fact]
    public void AnInvocationReceiver_RunsOnNoConstruction()
    {
        var calc = FeeBuilder.Standard();

        Assert.Equal(42.50m, calc.Calculate(new Order(10m)));
    }

    private static class FeeBuilder
    {
        public static FeeCalculator Standard() => new(TaxTable.Default);
    }
}

public class GenericRepositoryTests
{
    [Fact]
    public void TypeArgumentsAreOneCandidate()
    {
        var orders = new Repository<Order>();
        var invoices = new Repository<Invoice>();

        Assert.Single(orders.All());
        Assert.Empty(invoices.All());
    }
}
