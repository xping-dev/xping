using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xunit;

namespace Acme.Skips.Tests;

public class RemovedAttributeTests
{
    [Fact]
    public void AttributeRemoved()
    {
        Assert.True(Order.Sample().IsValid);
    }

    [Fact]
    public void ReplacedByACustomAttribute()
    {
        Assert.True(Order.Sample().IsPaid);
    }

    [Fact]
    public void NowAHelper()
    {
        Assert.True(Order.Sample().IsShipped);
    }

    [Fact]
    public void CallsTheFormerTest()
    {
        Assert.NotNull(Order.Sample());
    }

    [Fact]
    public void Overloaded()
    {
        Assert.Equal(3, Order.Sample().Lines.Count);
    }
}

[TestClass]
public class MarkerRemovedTests
{
    [TestMethod]
    public void First()
    {
        Assert.IsTrue(Order.Sample().IsValid);
    }

    [TestMethod]
    public void Second()
    {
        Assert.IsTrue(Order.Sample().IsPaid);
    }
}
