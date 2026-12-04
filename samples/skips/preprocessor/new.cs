using Xunit;

namespace Acme.Skips.Tests;

public class CompiledOutTests
{
#if false
    [Fact]
    public void IfFalse()
    {
        Assert.True(Order.Sample().IsValid);
    }
#endif

#if A && !A
    [Fact]
    public void Contradiction()
    {
        Assert.True(Order.Sample().IsPaid);
    }
#endif

    // The nested branch is read as part of the outer one: one disabled test, not two.
#if false
#if NET8_0
    [Fact]
    public void NestedUnderFalse()
    {
        Assert.True(Order.Sample().IsShipped);
    }
#endif
#endif

#if true
    [Fact]
    public void LiveUnderTrue()
    {
        Assert.NotNull(Order.Sample());
    }
#else
    [Fact]
    public void ElseOfTrue()
    {
        Assert.NotNull(Order.Sample().Lines);
    }
#endif

    // P4 defines every symbol a condition names, so this is live.
#if DISABLED
    [Fact]
    public void UnderAnUndefinedSymbol()
    {
        Assert.NotNull(Order.Sample().Customer);
    }
#endif

    // The middle branch is inactive in both P4 trees and not constant-false: lost.
#if NET8_0
    [Fact]
    public void FirstBranch()
    {
        Assert.Equal(1, Order.Sample().Version);
    }
#elif NET6_0
    [Fact]
    public void MiddleBranch()
    {
        Assert.Equal(2, Order.Sample().Version);
    }
#else
    [Fact]
    public void LastBranch()
    {
        Assert.Equal(3, Order.Sample().Version);
    }
#endif

    [Fact]
    public void StartsInside()
    {
        Assert.NotNull(Order.Sample());
#if false
    }

    [Fact]
    public void InARegionThatStartsInAMethod()
    {
        Assert.NotNull(Order.Sample().Lines);
#endif
    }

    // xping:ignore XP003: not attached, a directive is in between
#if false
    // xping:ignore XP003: compiled out until the new pricing ships
    [Fact]
    public void MarkersAboveAndInside()
    {
        Assert.Equal(3, Order.Sample().Lines.Count);
    }
#endif
}
