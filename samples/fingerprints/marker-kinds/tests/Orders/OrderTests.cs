using Xunit;

namespace Acme.Orders.Tests;

public class OrderTests
{
    [Fact]
    [TestFingerprint("d4c3b2a1-0f9e-4d8c-b7a6-5e4d3c2b1a09")]
    public void SharedInAnotherFile() { }

    [Fact]
    [TestFingerprint("0e1f2a3b-4c5d-4e6f-8a9b-c0d1e2f3a4b5")]
    public void PlacesOrder() { }
}
