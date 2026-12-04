using System;
using Xunit;

namespace Acme.Skips.Tests;

public class XunitSkipTests
{
    private const string Flaky = "flaky on CI";

    public static bool SandboxUp => Environment.GetEnvironmentVariable("SANDBOX") is not null;

    public static bool SandboxDown => !SandboxUp;

    [Fact(Skip = "flaky")]
    public void FactSkip() => Assert.True(SandboxUp);

    [Theory(Skip = "the rates are stale")]
    [InlineData(1)]
    public void TheorySkip(int rate) => Assert.True(rate > 0);

    // xUnit runs a test whose Skip is empty or null.
    [Fact(Skip = "")]
    public void EmptySkip() => Assert.True(SandboxUp);

    [Fact(Skip = null)]
    public void NullSkip() => Assert.True(SandboxUp);

    [Fact(Skip = Flaky)]
    public void ConstantReason() => Assert.True(SandboxUp);

    [Fact(Skip = "flaky " + "on Windows")]
    public void ConcatenatedReason() => Assert.True(SandboxUp);

    [Fact(Skip = $"flaky in {nameof(XunitSkipTests)}")]
    public void InterpolatedReason() => Assert.True(SandboxUp);

    [Fact(Skip = nameof(NameofReason))]
    public void NameofReason() => Assert.True(SandboxUp);

    // A constant from another file may be the null that means "run": nothing.
    [Fact(Skip = TestConstants.Off)]
    public void ReasonFromAnotherFile() => Assert.True(SandboxUp);

    [Fact(Skip = "needs the sandbox", SkipWhen = nameof(SandboxDown))]
    public void SkipWhenWithSkip() => Assert.True(SandboxUp);

    [Fact(Skip = "needs the sandbox", SkipUnless = nameof(SandboxUp))]
    public void SkipUnlessWithSkip() => Assert.True(SandboxUp);

    [Fact(SkipWhen = nameof(SandboxDown))]
    public void SkipWhenAlone() => Assert.True(SandboxUp);

    [Fact(SkipUnless = nameof(SandboxUp))]
    public void SkipUnlessAlone() => Assert.True(SandboxUp);

    [Fact(SkipExceptions = new[] { typeof(TimeoutException) })]
    public void SkipExceptions() => Assert.True(SandboxUp);

    [Fact(Explicit = true)]
    public void ExplicitTrue() => Assert.True(SandboxUp);

    [Fact(Explicit = false)]
    public void ExplicitFalse() => Assert.True(SandboxUp);

    [Fact]
    public void AssertSkip()
    {
        Assert.Skip("the archive is being rewritten");
    }

    [Fact]
    public void AssertSkipWhenTrue()
    {
        Assert.SkipWhen(true, "always");
    }

    [Fact]
    public void AssertSkipWhenFalse()
    {
        Assert.SkipWhen(false, "never");
    }

    [Fact]
    public void AssertSkipWhenCondition()
    {
        Assert.SkipWhen(SandboxDown, "sandbox down");
    }

    [Fact]
    public void AssertSkipUnless()
    {
        Assert.SkipUnless(SandboxUp, "sandbox down");
    }

    [SkippableFact]
    public void SkipIf()
    {
        Skip.If(SandboxDown);
    }

    [SkippableFact]
    public void SkipIfNot()
    {
        Skip.IfNot(SandboxUp, "sandbox down");
    }

    [SkippableFact]
    public void ThrowSkipException()
    {
        throw new SkipException("not on CI");
    }

    [Fact]
    public void ThrowForSkip()
    {
        throw SkipException.ForSkip("not on CI");
    }

    // Only a throw of the expression itself is a skip.
    [Fact]
    public void ForSkipStoredInALocal()
    {
        var skip = SkipException.ForSkip("later");
        Assert.NotNull(skip);
    }

    [Fact(Skip = "flaky", SkipExceptions = new[] { typeof(TimeoutException) })]
    public void SkipAndSkipExceptions() => Assert.True(SandboxUp);
}
