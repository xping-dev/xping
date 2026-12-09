namespace Acme.Billing;

public class FeeCalculator(TaxTable taxes) : IFeeCalculator
{
    private const decimal BaseFee = 32.50m;

    public decimal Calculate(Order order) => BaseFee + taxes.For(order.Country);
}
