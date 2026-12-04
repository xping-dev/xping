using System;
using Xunit;

namespace Acme.Skips.Tests;

public class XunitSkipTests
{
    public static bool SandboxUp => Environment.GetEnvironmentVariable("SANDBOX") is not null;

    [Fact]
    public void FactSkip() => Assert.True(SandboxUp);

    [Theory]
    [InlineData(1)]
    public void TheorySkip(int rate) => Assert.True(rate > 0);

    [Fact]
    public void EmptySkip() => Assert.True(SandboxUp);

    [Fact]
    public void NullSkip() => Assert.True(SandboxUp);

    [Fact]
    public void ConstantReason() => Assert.True(SandboxUp);

    [Fact]
    public void ConcatenatedReason() => Assert.True(SandboxUp);

    [Fact]
    public void InterpolatedReason() => Assert.True(SandboxUp);

    [Fact]
    public void NameofReason() => Assert.True(SandboxUp);

    [Fact]
    public void ReasonFromAnotherFile() => Assert.True(SandboxUp);

    [Fact]
    public void SkipWhenWithSkip() => Assert.True(SandboxUp);

    [Fact]
    public void SkipUnlessWithSkip() => Assert.True(SandboxUp);

    [Fact]
    public void SkipWhenAlone() => Assert.True(SandboxUp);

    [Fact]
    public void SkipUnlessAlone() => Assert.True(SandboxUp);

    [Fact]
    public void SkipExceptions() => Assert.True(SandboxUp);

    [Fact]
    public void ExplicitTrue() => Assert.True(SandboxUp);

    [Fact]
    public void ExplicitFalse() => Assert.True(SandboxUp);

    [Fact]
    public void AssertSkip() => Assert.True(SandboxUp);

    [Fact]
    public void AssertSkipWhenTrue() => Assert.True(SandboxUp);

    [Fact]
    public void AssertSkipWhenFalse() => Assert.True(SandboxUp);

    [Fact]
    public void AssertSkipWhenCondition() => Assert.True(SandboxUp);

    [Fact]
    public void AssertSkipUnless() => Assert.True(SandboxUp);

    [Fact]
    public void SkipIf() => Assert.True(SandboxUp);

    [Fact]
    public void SkipIfNot() => Assert.True(SandboxUp);

    [Fact]
    public void ThrowSkipException() => Assert.True(SandboxUp);

    [Fact]
    public void ThrowForSkip() => Assert.True(SandboxUp);

    [Fact]
    public void ForSkipStoredInALocal() => Assert.True(SandboxUp);

    [Fact]
    public void SkipAndSkipExceptions() => Assert.True(SandboxUp);
}
