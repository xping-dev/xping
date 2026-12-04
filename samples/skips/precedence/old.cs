using NUnit.Framework;

namespace Acme.Skips.Tests;

public class IgnoredClassTests
{
    [Test]
    public void TheClassSkipWins() => Assert.That(Sandbox.IsUp, Is.True);
}

public class PrecedenceTests
{
    [Test]
    public void TheUnconditionalSkipWins() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void TheFirstRuntimeSkipWins() => Assert.That(Sandbox.IsUp, Is.True);
}
