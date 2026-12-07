using Xunit;

namespace Acme.Untracked.Tests;

public class CommittedTests
{
    [Fact]
    [TestFingerprint("2c3d4e5f-6a7b-4c8d-9e0f-1a2b3c4d5e6f")]
    public void IsCommitted() { }
}
