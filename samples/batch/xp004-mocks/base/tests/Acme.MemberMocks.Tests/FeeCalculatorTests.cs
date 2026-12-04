using System;
using Moq;
using NSubstitute;
using Xunit;

namespace Acme.MemberMocks.Tests;

public abstract class CalculatorTestBase
{
    protected readonly TaxTable Table = TaxTable.Default;
}

public class FeeCalculatorTests : CalculatorTestBase
{
    private readonly InMemoryFeeRepository _repository = new(TaxTable.Default);
    private readonly SystemClock _clock = new();

    [Fact]
    public void Calculate_UsesTheMembers()
    {
        var calculator = new FeeCalculator(_repository, Table, _clock);

        Assert.Equal(42.50m, calculator.Calculate(new Order(100m)));
    }
}
