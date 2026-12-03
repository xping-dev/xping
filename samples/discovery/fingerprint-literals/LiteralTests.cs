using Xunit;

namespace Acme.Discovery.Fingerprints;

public static class Ids
{
    public const string Checkout = "fp-constant";
}

// A class attribute is not a marker.
[TestFingerprint("fp-on-the-class")]
public class LiteralTests
{
    [Fact, TestFingerprint("fp-plain")]
    public void Plain() { }

    [Fact]
    [TestFingerprintAttribute("fp-suffixed")]
    public void Suffixed() { }

    [Fact]
    [XpingFingerprint("fp-xping")]
    public void Xping() { }

    [Fact]
    [XpingFingerprintAttribute("fp-xping-suffixed")]
    public void XpingSuffixed() { }

    [Fact]
    [Xping.Sdk.TestFingerprint("fp-qualified")]
    public void Qualified() { }

    [Fact]
    [global::Xping.Sdk.TestFingerprintAttribute("fp-global")]
    public void Global() { }

    [Fact]
    [TestFingerprint(@"fp-verbatim")]
    public void Verbatim() { }

    [Fact]
    [TestFingerprint("""fp-raw""")]
    public void Raw() { }

    [Fact]
    [TestFingerprint("  fp-padded  ")]
    public void Padded() { }

    [Fact]
    [TestFingerprint("")]
    public void Empty() { }

    [Theory]
    [InlineData(1)]
    public void OnAParameter([TestFingerprint("fp-on-a-parameter")] int value) { }

    [Fact]
    [TestFingerprint("""
        fp-multi-line-raw
        """)]
    public void MultiLineRaw() { }

    [Fact]
    [TestFingerprint(@"fp-multi-line
verbatim")]
    public void MultiLineVerbatim() { }

    [Fact]
    [TestFingerprint(Ids.Checkout)]
    public void Constant() { }

    [Fact]
    [TestFingerprint(nameof(NameOf))]
    public void NameOf() { }

    [Fact]
    [TestFingerprint("fp-" + "concatenated")]
    public void Concatenation() { }

    [Fact]
    [TestFingerprint($"fp-interpolated")]
    public void Interpolation() { }

    [Fact]
    [TestFingerprint("fp\tescaped")]
    public void EscapeInARegularLiteral() { }

    [Fact]
    [TestFingerprint(@"say ""hi""")]
    public void EscapeInAVerbatimLiteral() { }

    [Fact]
    [TestFingerprint(id: "fp-named")]
    public void NamedArgument() { }

    [Fact]
    [TestFingerprint(Value = "fp-property")]
    public void PropertyAssignment() { }

    [Fact]
    [TestFingerprint]
    public void NoArgument() { }
}
