using Xunit;

namespace Acme.Skips.Tests;

public class CompiledOutTests
{
    [Fact]
    public void IfFalse()
    {
        Assert.True(Order.Sample().IsValid);
    }

    [Fact]
    public void Contradiction()
    {
        Assert.True(Order.Sample().IsPaid);
    }

    [Fact]
    public void NestedUnderFalse()
    {
        Assert.True(Order.Sample().IsShipped);
    }

    [Fact]
    public void LiveUnderTrue()
    {
        Assert.NotNull(Order.Sample());
    }

    [Fact]
    public void ElseOfTrue()
    {
        Assert.NotNull(Order.Sample().Lines);
    }

    [Fact]
    public void UnderAnUndefinedSymbol()
    {
        Assert.NotNull(Order.Sample().Customer);
    }

    [Fact]
    public void FirstBranch()
    {
        Assert.Equal(1, Order.Sample().Version);
    }

    [Fact]
    public void MiddleBranch()
    {
        Assert.Equal(2, Order.Sample().Version);
    }

    [Fact]
    public void LastBranch()
    {
        Assert.Equal(3, Order.Sample().Version);
    }

    [Fact]
    public void StartsInside()
    {
        Assert.NotNull(Order.Sample());
    }

    [Fact]
    public void InARegionThatStartsInAMethod()
    {
        Assert.NotNull(Order.Sample().Lines);
    }

    [Fact]
    public void MarkersAboveAndInside()
    {
        Assert.Equal(3, Order.Sample().Lines.Count);
    }
}
