using Xunit;

namespace Acme.Prefix.Tests;

public class LongerTests
{
    [Fact]
    [TestFingerprint("abcdef")]
    public void OnlyTheLongValue() { }
}
