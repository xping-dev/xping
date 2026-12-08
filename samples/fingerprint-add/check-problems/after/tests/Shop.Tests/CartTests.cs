using Xping.Sdk;
using Xunit;

namespace Shop.Tests;

public static class Ids
{
    public const string Shipping = "2c3d4e5f-6a7b-4c8d-9e0f-1a2b3c4d5e6f";
}

public class CartTests
{
    [Fact]
    public void AddsItem()
    {
    }

    // xping:fp 3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93
    [Fact]
    public void Removes()
    {
        // Was 7c8d9e0f-1a2b-4c3d-8e4f-5a6b7c8d9e0f before the split.
        var note = "7c8d9e0f-1a2b-4c3d-8e4f-5a6b7c8d9e0f";
        Assert.NotNull(note);
    }

    [Fact]
    [XpingFingerprint(Ids.Shipping)]
    public void Ships()
    {
    }
}
