using Acme.Billing;
using FluentAssertions;
using Xunit;

namespace Acme.Billing.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_StandardOrder_ReturnsFee()
    {
        var calculator = new FeeCalculator(TaxTable.Default);

        var fee = calculator.Calculate(Order.Sample());

        Assert.Equal(40.00m, fee);
    }
}
