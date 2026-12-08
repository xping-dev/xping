using System;
using AutoFixture.Xunit2;
using Moq;
using NSubstitute;
using Xunit;

namespace Acme.MemberMocks.Tests;

public abstract class CalculatorTestBase
{
    protected readonly Mock<ITaxTable> Table = new();
}

public class FeeCalculatorTests : CalculatorTestBase
{
    private readonly Mock<IFeeRepository> _repository;
    private readonly IClock _clock = Substitute.For<IClock>();
    private IAuditLog _audit = Substitute.For<IAuditLog>();
    private readonly FeeCalculator _calculator = new(TaxTable.Default);
    private readonly Mock<INotifier> _notifier = new();

    public FeeCalculatorTests()
    {
        _repository = new Mock<IFeeRepository>();
    }

    [Fact]
    public void Calculate_UsesTheMembers()
    {
        _repository.Setup(r => r.Load()).Returns(TaxTable.Default);
        _clock.Now.Returns(DateTime.UnixEpoch);
        _audit.Write(Arg.Any<string>()).Returns(true);
        Table.Setup(t => t.Rate).Returns(0.2m);

        var calculator = new FeeCalculator(_repository.Object, Table.Object, _clock, _audit);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
    }

    [Theory]
    [AutoData]
    public void Calculate_WithAFrozenMock([Frozen] Mock<IFeeRepository> repository, FeeCalculator sut)
    {
        repository.Setup(r => r.Load()).Returns(TaxTable.Default);

        Assert.Equal(42.50m, sut.Calculate(new Order(100m)));
    }

    [Fact]
    public void Calculate_WithTheConstructedMember() =>
        Assert.Equal(1m, _calculator.Calculate(new Order(1m)));

    public void Reset()
    {
        _audit = Substitute.For<IAuditLog>();
    }
}
