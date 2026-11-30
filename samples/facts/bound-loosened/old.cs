using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class PremiumFeeTests
{
    [Fact]
    public void Calculate_PremiumOrder_ChargesAFee()
    {
        var calculator = new FeeCalculator(TaxTable.Default);

        var fee = calculator.Calculate(Order.Premium());

        Assert.True(fee > 100);
    }

    [Fact]
    public void Score_IsOnTheRatingScale()
    {
        var rater = new RiskRater();

        var x = rater.Score(Customer.Sample());

        Assert.InRange(x, 1, 10);
    }
}
