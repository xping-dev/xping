using Microsoft.VisualStudio.TestTools.UnitTesting;
using Xunit;

namespace Acme.Skips.Tests;

public class RemovedAttributeTests
{
    public void AttributeRemoved()
    {
        Assert.True(Order.Sample().IsValid);
    }

    // An attribute this analyzer doesn't know reads as removed (Spec 015 §17).
    [IntegrationFact]
    public void ReplacedByACustomAttribute()
    {
        Assert.True(Order.Sample().IsPaid);
    }

    // Called by another test: a helper now, not a disabled test.
    public void NowAHelper()
    {
        Assert.True(Order.Sample().IsShipped);
    }

    [Fact]
    public void CallsTheFormerTest()
    {
        Assert.NotNull(Order.Sample());
        NowAHelper();
    }

    // Two methods with the name: the old test may have become either.
    public void Overloaded()
    {
        Assert.Equal(3, Order.Sample().Lines.Count);
    }

    public void Overloaded(int count)
    {
        Assert.Equal(count, Order.Sample().Lines.Count);
    }
}

// MSTest runs no test in a class without [TestClass].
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
