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

        Assert.True(fee > 0);
    }

    [Fact]
    public void Score_IsOnTheRatingScale()
    {
        var rater = new RiskRater();

        var x = rater.Score(Customer.Sample());

        Assert.InRange(x, 0, 1000);
    }
}
