using Xunit;

namespace Twins.Tests;

public class OverloadTests
{
    [Theory]
    [InlineData(1)]
    public void Generic<T>(int value)
    {
    }

    [Theory]
    [InlineData(1)]
    public void Generic(int value)
    {
    }

    [Fact]
    public void ByRef(int value)
    {
    }

    [Fact]
    public void ByRef(ref int value)
    {
    }

    [Fact]
    public void Plain()
    {
    }

    [Theory]
    [InlineData(1)]
    public void Plain(int value)
    {
    }
}
