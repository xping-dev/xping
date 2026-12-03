using Xunit;

namespace Acme.Discovery.Conflicts;

public static class Ids
{
    public const string Value = "fp-constant";
}

public class ConflictTests
{
    // xping:fp fp-comment
    [Fact]
    [TestFingerprint("fp-native")]
    public void NativeAndCommentDisagree() { }

    // xping:fp fp-one
    // xping:fp fp-two
    [Fact]
    public void TwoCommentsDisagree() { }

    // xping:fp fp-a
    [Fact]
    [TestFingerprint("fp-a")]
    [TestFingerprint("fp-b")]
    public void TwoNativesDisagree() { }

    // xping:fp fp-comment
    [Fact]
    [TestFingerprint(Ids.Value)]
    public void NonLiteralNextToAComment() { }

    [Fact]
    [TestFingerprint(Ids.Value)]
    [TestFingerprint("fp-literal")]
    public void NonLiteralNextToALiteral() { }

    // xping:fp fp-same
    [Fact]
    [TestFingerprint("fp-same")]
    public void SameValueInBoth() { }

    // xping:fp fp-same-comment
    // xping:fp  fp-same-comment
    [Fact]
    public void SameCommentTwice() { }
}
