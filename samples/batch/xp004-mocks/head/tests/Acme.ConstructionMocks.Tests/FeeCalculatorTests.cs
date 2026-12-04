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
    public void Calculate_IgnoresWhatIsNotAConstruction()
    {
        var amounts = new decimal[] { 1m, 2m };
        var more = new[] { 3m };
        var anonymous = new { Amount = 1m };
        var money = new Money(1m);
        var changed = money with { Amount = 2m };
        Func<int> next = new Func<int>(() => 1);
        var calculator = new Mock<IFeeCalculator>();

        Assert.NotNull(changed);
    }

    [Fact]
    public void Calculate_WithADeclaredSut()
    {
        FeeCalculator sut = CreateSut();

        Assert.Equal(42.50m, sut.Calculate(new Order(100m)));
    }

    [Fact]
    public void Calculate_WithAnUntypedSut()
    {
        var sut = CreateSut();

        Assert.Equal(42.50m, sut.Calculate(new Order(100m)));
    }

    [Theory]
    [MemberData(nameof(Calculators))]
    public void Calculate_WithParameters(FeeCalculator systemUnderTest, IFeeCalculator subject)
    {
        Assert.Equal(subject.Calculate(new Order(1m)), systemUnderTest.Calculate(new Order(1m)));
    }

    [Fact]
    public void Calculate_ThroughTheMock()
    {
        var calculator = new Mock<IFeeCalculator>();
        IFeeCalculator sut = calculator.Object;

        Assert.Equal(0m, sut.Calculate(new Order(100m)));
    }

    public static TheoryData<FeeCalculator, IFeeCalculator> Calculators => new();

    private static FeeCalculator CreateSut() => new(TaxTable.Default);
}

public class TaxTableTests
{
    private readonly TaxTable _sut;

    public TaxTableTests()
    {
        _sut = TaxTable.Load();
    }

    [Fact]
    public void Rate_IsTwentyPercent() => Assert.Equal(0.2m, _sut.Rate);
}

public class InvoiceTests
{
    private Invoice Subject { get; } = Invoice.Empty;

    [Fact]
    public void Lines_AreEmpty() => Assert.Empty(Subject.Lines);
}
