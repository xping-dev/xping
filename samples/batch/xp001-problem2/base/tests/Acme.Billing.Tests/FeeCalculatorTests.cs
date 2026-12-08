using Acme.Billing;
using Moq;
using Xunit;

namespace Acme.Billing.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_StandardOrder_AppliesFeeAndTax()
    {
        var calculator = new FeeCalculator(TaxTable.Default);
        var order = Order.Sample();

        var fee = calculator.Calculate(order);
        var breakdown = calculator.Breakdown(order);

        Assert.Equal(42.50m, fee);
        Assert.Equal(8.93m, breakdown.Tax);
        Assert.Equal(51.43m, breakdown.Total);
        Assert.Equal("EUR", breakdown.Currency);
    }

    [Fact]
    public void Calculate_CrossBorderOrder_AddsSurcharge()
    {
        var calculator = new FeeCalculator(TaxTable.Default);

        var fee = calculator.Calculate(Order.CrossBorder());

        Assert.Equal(47.25m, fee);
    }
}
