using Xunit;

namespace Twins.Tests;

public class OverloadTests
{
    // xping:fp 00000000-0000-4000-8000-000000000001
    [Theory]
    [InlineData(1)]
    public void Generic<T>(int value)
    {
    }

    // xping:fp 00000000-0000-4000-8000-000000000002
    [Theory]
    [InlineData(1)]
    public void Generic(int value)
    {
    }

    // xping:fp 00000000-0000-4000-8000-000000000003
    [Fact]
    public void ByRef(int value)
    {
    }

    // xping:fp 00000000-0000-4000-8000-000000000004
    [Fact]
    public void ByRef(ref int value)
    {
    }

    // xping:fp 00000000-0000-4000-8000-000000000005
    [Fact]
    public void Plain()
    {
    }

    // xping:fp 00000000-0000-4000-8000-000000000006
    [Theory]
    [InlineData(1)]
    public void Plain(int value)
    {
    }
}
