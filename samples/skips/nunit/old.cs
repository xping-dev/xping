using System;
using NUnit.Framework;

namespace Acme.Skips.Tests;

public class NUnitSkipTests
{
    [Test]
    public void IgnoreOnTheMethod() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void IgnoreUntil() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ExplicitBare() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ExplicitWithReason() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void PlatformWithReason() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssertIgnore() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssertIgnoreWithoutAReason() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssertInconclusive() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssertInconclusiveWithoutAReason() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ThrowIgnoreException() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ThrowInconclusiveException() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssumeCondition() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssumeConditionWithMessage() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssumeFalse() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void AssumeConstraint() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void IgnoreCaughtAsIgnoreException() => Assert.That(Sandbox.IsUp, Is.True);
}

public class IgnoredClassTests
{
    [Test]
    public void InheritsTheClassIgnore() => Assert.That(Sandbox.IsUp, Is.True);
}

public class ExplicitClassTests
{
    [Test]
    public void InheritsTheClassExplicit() => Assert.That(Sandbox.IsUp, Is.True);
}

[TestFixture]
public class IgnoredFixtureTests
{
    [Test]
    public void InheritsTheFixtureIgnore() => Assert.That(Sandbox.IsUp, Is.True);
}

[TestFixture("en")]
[TestFixture("de")]
public class TwoFixtureTests(string culture)
{
    [Test]
    public void OneFixtureIsIgnored() => Assert.That(culture, Is.Not.Empty);
}

[TestFixture]
public class IgnoreReasonFixtureTests
{
    [Test]
    public void InheritsTheIgnoreReason() => Assert.That(Sandbox.IsUp, Is.True);
}

[TestFixture]
public class ExplicitFixtureTests
{
    [Test]
    public void InheritsTheFixtureExplicit() => Assert.That(Sandbox.IsUp, Is.True);
}
