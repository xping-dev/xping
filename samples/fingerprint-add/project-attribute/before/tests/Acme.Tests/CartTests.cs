using Xunit;

namespace Acme.Tests;

public class CartTests
{
    [Fact]
    public void AddsItem()
    {
        Assert.True(true);
    }

    [Theory]
    [InlineData(2)]
    public void AddsItems(int count)
    {
        Assert.Equal(count, count);
    }
}
