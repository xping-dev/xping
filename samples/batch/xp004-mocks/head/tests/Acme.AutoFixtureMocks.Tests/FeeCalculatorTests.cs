using AutoFixture;
using Moq;
using Xunit;

namespace Acme.AutoFixtureMocks.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var fixture = new Fixture();
        var calculator = fixture.Create<FeeCalculator>();
        var table = fixture.Freeze<TaxTable>();
        var order = fixture.Build<Order>().With(o => o.Amount, 100m).Create();
        var unknown = fixture.Create<IFeeCalculator>();
        var orders = fixture.CreateMany<Order>();

        Assert.Equal(42.50m, calculator.Calculate(order));
    }

    [Fact]
    public void Calculate_WithFrozenMocks()
    {
        var fixture = new Fixture();
        var repository = fixture.Create<Mock<IFeeRepository>>();
        var table = fixture.Freeze<Mock<ITaxTable>>();
        table.Setup(t => t.Rate).Returns(0.2m);

        var calculator = new FeeCalculator(repository.Object, table.Object);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
    }

    [Fact]
    public void AnInlineFactoryCall_PassedToAHelper_IsActedOn()
    {
        var fixture = new Fixture();
        AssertFee(fixture.Create<FeeCalculator>());
    }

    [Fact]
    public void AnInlineCreation_PassedToAHelper_IsActedOn()
    {
        AssertFee(new FeeCalculator(TaxTable.Default));
    }

    private static void AssertFee(FeeCalculator calc) => Assert.Equal(42.50m, calc.Calculate(new Order(10m)));
}
