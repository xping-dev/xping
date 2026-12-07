using Xping.Sdk;
using Xunit;

namespace Shop.Tests;

public class CartTests
{
    [Fact]
    [XpingFingerprint("3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93")]
    public void AddsItem()
    {
    }

    // xping:fp 4e5f6a7b-8c9d-4e0f-9a1b-2c3d4e5f6a7b
    [Fact]
    public void Removes()
    {
    }

#if NET8_0
    // xping:fp 5a6b7c8d-9e0f-4a1b-8c2d-3e4f5a6b7c8d
    [Fact]
    public void Runs()
    {
    }
#else
    // xping:fp 5a6b7c8d-9e0f-4a1b-8c2d-3e4f5a6b7c8d
    [Fact]
    public void Runs()
    {
    }
#endif
}
