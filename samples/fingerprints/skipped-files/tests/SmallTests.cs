using Xunit;

namespace Acme.Skipped.Tests;

public class SmallTests
{
    [Fact]
    [TestFingerprint("a9b8c7d6-e5f4-4a3b-9c2d-1e0f2a3b4c5d")]
    public void IsRead() { }
}
