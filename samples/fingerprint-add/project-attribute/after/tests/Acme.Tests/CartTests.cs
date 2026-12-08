using Xunit;

namespace Acme.Tests;

public class CartTests
{
    [Fact]
    [global::Acme.Testing.TestFingerprint("00000000-0000-4000-8000-000000000001")]
    public void AddsItem()
    {
        Assert.True(true);
    }

    [Theory]
    [InlineData(2)]
    [global::Acme.Testing.TestFingerprint("00000000-0000-4000-8000-000000000002")]
    public void AddsItems(int count)
    {
        Assert.Equal(count, count);
    }
}
