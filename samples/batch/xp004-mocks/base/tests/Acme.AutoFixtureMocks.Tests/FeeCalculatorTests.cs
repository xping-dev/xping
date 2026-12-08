using Moq;
using Xunit;

namespace Acme.AutoFixtureMocks.Tests;

// No `using AutoFixture;`: none of its calls is read.
public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsTheFee()
    {
        var fixture = new AutoFixture.Fixture();
        var calculator = fixture.Create<FeeCalculator>();
        var table = fixture.Freeze<TaxTable>();
        var order = fixture.Build<Order>().With(o => o.Amount, 100m).Create();

        Assert.Equal(42.50m, calculator.Calculate(order));
    }

    [Fact]
    public void Calculate_WithFrozenMocks()
    {
        var fixture = new AutoFixture.Fixture();
        var repository = fixture.Create<Mock<IFeeRepository>>();
        var table = fixture.Freeze<Mock<ITaxTable>>();
        table.Setup(t => t.Rate).Returns(0.2m);

        var calculator = new FeeCalculator(repository.Object, table.Object);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
    }
}
