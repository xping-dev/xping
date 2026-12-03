using Xunit;
using Xping.Sdk;

namespace Shop.Tests;

// The same FQN as ProjectB/CartTests.cs, in another test project. Only this one has a fingerprint.
public class CartTests
{
    [Fact]
    [TestFingerprint("cart-adds")]
    public void Adds() { }
}
