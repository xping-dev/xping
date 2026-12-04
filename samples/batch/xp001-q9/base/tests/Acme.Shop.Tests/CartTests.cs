using Acme.Shop;
using Xunit;

namespace Acme.Shop.Tests;

public class CartTests
{
    [Fact]
    public void Add_SeveralItems_KeepsEveryItem()
    {
        var cart = new Cart();

        cart.Add(Item.Of("apple"), Item.Of("pear"), Item.Of("plum"));
        var items = cart.Items;

        Assert.Equal(3, items.Count);
    }
}
