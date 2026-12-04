using System;
using NUnit.Framework;

namespace Acme.Skips.Tests;

public class NUnitSkipTests
{
    [Test, Ignore("waiting for the tax service sandbox")]
    public void IgnoreOnTheMethod() => Assert.That(Sandbox.IsUp, Is.True);

    // No clock is read: a dated ignore is conditional.
    [Test, Ignore("until the fix ships", Until = "2027-01-01")]
    public void IgnoreUntil() => Assert.That(Sandbox.IsUp, Is.True);

    [Test, Explicit]
    public void ExplicitBare() => Assert.That(Sandbox.IsUp, Is.True);

    [Test, Explicit("runs against the live sandbox")]
    public void ExplicitWithReason() => Assert.That(Sandbox.IsUp, Is.True);

    [Test, Platform("Win", Reason = "reads the registry")]
    public void PlatformWithReason() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssertIgnore()
    {
        Assert.Ignore("sandbox down");
    }

    [Test]
    public void AssertIgnoreWithoutAReason()
    {
        Assert.Ignore();
    }

    [Test]
    public void AssertInconclusive()
    {
        Assert.Inconclusive("no rates published yet");
    }

    [Test]
    public void AssertInconclusiveWithoutAReason()
    {
        Assert.Inconclusive();
    }

    [Test]
    public void ThrowIgnoreException()
    {
        throw new IgnoreException("not on CI");
    }

    [Test]
    public void ThrowInconclusiveException()
    {
        throw new InconclusiveException("no data yet");
    }

    [Test]
    public void AssumeCondition()
    {
        Assume.That(Sandbox.IsUp);
    }

    [Test]
    public void AssumeConditionWithMessage()
    {
        Assume.That(Sandbox.IsUp, "sandbox down");
    }

    [Test]
    public void AssumeFalse()
    {
        Assume.That(false);
    }

    [Test]
    public void AssumeConstraint()
    {
        Assume.That(Sandbox.Url, Is.Not.Null);
    }

    // The catch swallows the ignore: the test runs.
    [Test]
    public void IgnoreCaughtAsIgnoreException()
    {
        try
        {
            Assert.Ignore("never");
        }
        catch (IgnoreException)
        {
        }
    }
}

[Ignore("the whole class waits for the sandbox")]
public class IgnoredClassTests
{
    [Test]
    public void InheritsTheClassIgnore() => Assert.That(Sandbox.IsUp, Is.True);
}

[Explicit]
public class ExplicitClassTests
{
    [Test]
    public void InheritsTheClassExplicit() => Assert.That(Sandbox.IsUp, Is.True);
}

[TestFixture(Ignore = "one fixture, ignored")]
public class IgnoredFixtureTests
{
    [Test]
    public void InheritsTheFixtureIgnore() => Assert.That(Sandbox.IsUp, Is.True);
}

// Two fixtures: the ignore skips the "en" instance only.
[TestFixture("en", Ignore = "no translations yet")]
[TestFixture("de")]
public class TwoFixtureTests(string culture)
{
    [Test]
    public void OneFixtureIsIgnored() => Assert.That(culture, Is.Not.Empty);
}

[TestFixture(IgnoreReason = "the sandbox is gone")]
public class IgnoreReasonFixtureTests
{
    [Test]
    public void InheritsTheIgnoreReason() => Assert.That(Sandbox.IsUp, Is.True);
}

[TestFixture(Explicit = true, Reason = "slow")]
public class ExplicitFixtureTests
{
    [Test]
    public void InheritsTheFixtureExplicit() => Assert.That(Sandbox.IsUp, Is.True);
}
