using Xunit;

namespace Acme.Prefix.Tests;

public class PrefixTests
{
    [Fact]
    [TestFingerprint("abc")]
    public void Short() { }

    // xping:fp abcdef
    [Fact]
    public void Long() { }
}
