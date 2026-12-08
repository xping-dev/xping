using Xping.Sdk;
using Xunit;

namespace Problems.Tests;

public static class Ids
{
    public const string Checkout = "7d8c9b0a-1e2f-4a3b-8c4d-6e7f8a9b0c1d";
}

public class ProblemTests
{
    [Fact]
    [XpingFingerprint("00000000-0000-4000-8000-000000000001")]
    public void BlankLiteral()
    {
    }

    [Fact]
    [XpingFingerprint("00000000-0000-4000-8000-000000000002")]
    public void WhitespaceLiteral()
    {
    }

    [Fact]
    [XpingFingerprint(Ids.Checkout)]
    public void ConstantArgument()
    {
    }

    // xping:fp 8e9d0c1b-2f3a-4b4c-9d5e-7f8a9b0c1d2e
    // xping:fp 9f0e1d2c-3a4b-4c5d-8e6f-8a9b0c1d2e3f
    [Fact]
    public void CommentsDisagree()
    {
    }

    // xping:fp 0a1f2e3d-4b5c-4d6e-9f7a-9b0c1d2e3f4a
    [Fact]
    [XpingFingerprint("1b2a3f4e-5c6d-4e7f-8a8b-0c1d2e3f4a5b")]
    public void NativeWins()
    {
    }

    [Fact]
    [XpingFingerprint("00000000-0000-4000-8000-000000000003")]
    public void Plain()
    {
    }
}
