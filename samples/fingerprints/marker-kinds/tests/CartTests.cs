using Xunit;

namespace Acme.Cart.Tests;

public class CartTests
{
    [Fact]
    [TestFingerprint("3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93")]
    public void AddsItem() { }

    // xping:fp 6a1d4e7c-2b3f-4c5d-8e9f-0a1b2c3d4e5f
    [Fact]
    public void RemovesItem() { }

    // xping:fp 9c8b7a6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d
    [Fact]
    [TestFingerprint("b1c2d3e4-f5a6-4b7c-8d9e-0f1a2b3c4d5e")]
    public void MarkersDisagree() { }

    [Fact]
    [TestFingerprint("d4c3b2a1-0f9e-4d8c-b7a6-5e4d3c2b1a09")]
    public void SharedInClass() { }
}

public class CheckoutTests
{
    // xping:fp d4c3b2a1-0f9e-4d8c-b7a6-5e4d3c2b1a09
    [Fact]
    public void SharedInAnotherClass() { }
}
