#if XUNIT_V3
using Xunit.Sdk;
#endif
using Xping.Sdk;
using Xunit;

namespace Shop.Tests;

public class OrderTests
{
    [Fact]
    [XpingFingerprint("9c4e2a71-5d3b-4f8e-a1c6-7b2d9e0f3a48")]
    public void Ships()
    {
    }

    // xping:fp 00000000-0000-4000-8000-000000000004
    [Fact]
    public void Cancels()
    {
    }
}
