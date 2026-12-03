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
        Assert.Equal(2, this._cart.Items[0].Quantity);
        Assert.Equal("Widget", (_cart.Items[0]).Sku);
        Assert.NotNull(_cart.Owner!);
    }

    [Fact]
    public void NullConditionalIsKept()
    {
        var order = Orders.Find(42);
        Assert.Equal("ACME", order.Customer?.Name);
    }

    [Fact]
    public void CountMembersFold()
    {
        var order = Orders.Find(42);
        Assert.Equal(4, order.Lines.Count);
        Assert.Equal(4, order.Skus.Length);
        Assert.Equal(4, order.Skus.LongLength);
        Assert.Equal(4, order.Lines.Count());
        Assert.Equal(4, order.Lines.LongCount());
        Assert.Equal(4, order.Customer?.Orders.Count);
        Assert.Equal(4, order.Customer?.Count);
    }

    [Fact]
    public void ACountWithAPredicateIsNotFolded()
    {
        var order = Orders.Find(42);
        Assert.Equal(1, order.Lines.Count(line => line.Paid));
        Assert.Equal(1, order.Lines.Total);
    }

    [Fact]
    public void ACopiedLocalIsItsOwnRoot()
    {
        var order = Orders.Find(42);
        var total = order.Total;
        Assert.Equal(30.00m, total);
    }
}
