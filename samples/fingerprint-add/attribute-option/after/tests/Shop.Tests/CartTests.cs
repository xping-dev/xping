using Xunit;

namespace Shop.Tests;

public class CartTests
{
    /// <summary>Adds one item.</summary>
    [Fact]
    [global::Xping.TestFingerprint("00000000-0000-4000-8000-000000000001")]
    public void AddsItem()
    {
    }

    [Theory]
    [InlineData(1)]
    [global::Xping.TestFingerprint("00000000-0000-4000-8000-000000000002")]
    public void RemovesItem(int count)
    {
    }
}
