namespace Acme.Shop;

public sealed class Cart
{
    private readonly List<decimal> _prices = [];

    public void Add(decimal price)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        _prices.Add(price);
    }

    public decimal Total() => _prices.Sum();
}
