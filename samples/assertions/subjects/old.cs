using System.Linq;
using Acme.Shop;
using Xunit;

namespace Acme.Shop.Tests;

public class CartSubjectTests
{
    private readonly Cart _cart = new();

    [Fact]
    public void ThisParenthesesAndBangAreDropped()
    {
        _cart.Add("Widget", 2);
        Assert.Equal(2, _cart.Items[0].Quantity);
        Assert.Equal("Widget", _cart.Items[0].Sku);
        Assert.NotNull(_cart.Owner);
    }

    [Fact]
    public void NullConditionalIsKept()
    {
        var order = Orders.Find(42);
        Assert.Equal("ACME", order.Customer.Name);
    }

    [Fact]
    public void CountMembersFold()
    {
        var order = Orders.Find(42);
        Assert.Equal(3, order.Lines.Count);
        Assert.Equal(3, order.Skus.Length);
        Assert.Equal(3, order.Skus.LongLength);
        Assert.Equal(3, order.Lines.Count());
        Assert.Equal(3, order.Lines.LongCount());
        Assert.Equal(3, order.Customer?.Orders.Count);
        Assert.Equal(3, order.Customer?.Count);
    }

    [Fact]
    public void ACountWithAPredicateIsNotFolded()
    {
        var order = Orders.Find(42);
        Assert.Equal(2, order.Lines.Count(line => line.Paid));
        Assert.Equal(2, order.Lines.Total);
    }

    [Fact]
    public void ACopiedLocalIsItsOwnRoot()
    {
        var order = Orders.Find(42);
        Assert.Equal(30.00m, order.Total);
    }
}
