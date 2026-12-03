using Xunit;

namespace Acme.Discovery.Preprocessor;

public class ConditionalTests
{
#if NET8_0_OR_GREATER
    [Fact]
    public void UnderNet8OrGreater() { }
#endif

#if !NET48
    [Fact]
    public void UnderNotNet48() { }
#endif

#if NET48
    [Fact]
    public void UnderNet48() { }
#else
    [Fact]
    public void UnderElse() { }
#endif

#if DEBUG
    [Fact]
    public void UnderDebug() { }
#endif

#if NET6_0
    [Fact]
    public void FirstBranch() { }
#elif NET7_0
    // Lost under P4: inactive in both trees, though not constant-false.
    [Fact]
    public void MiddleElif() { }
#else
    [Fact]
    public void LastElse() { }
#endif

#if NET8_0_OR_GREATER && !WINDOWS
    // Lost under P4, like the middle #elif.
    [Fact]
    public void MixedCondition() { }
#endif

#if false
    [Fact]
    public void IfFalse() { }
#endif

#if NET8_0_OR_GREATER
    [Fact]
    public void BothBranches() { }
#else
    [Fact]
    public void BothBranches() { }
#endif

    [Fact]
    public void IfInsideTheBody()
    {
#if NET8_0_OR_GREATER
        Assert.True(true);
#else
        Assert.False(false);
#endif
    }

#if NET8_0_OR_GREATER
    [Fact]
#else
    [Fact(Skip = "net48 only")]
#endif
    public void IfAroundTheAttribute() { }

#if NET8_0_OR_GREATER
    [TestFingerprint("fp-net8")]
#endif
    [Fact]
    public void FingerprintUnderIf() { }
}
