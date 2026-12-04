using NUnit.Framework;

namespace Acme.Skips.Tests;

// The class's ignore comes first in source order: it wins over the method's explicit.
[Ignore("the whole class waits for the sandbox")]
public class IgnoredClassTests
{
    [Test, Explicit("slow")]
    public void TheClassSkipWins() => Assert.That(Sandbox.IsUp, Is.True);
}

public class PrecedenceTests
{
    // An unconditional skip wins over a conditional one, wherever it is.
    [Test, Platform("Win", Reason = "reads the registry")]
    public void TheUnconditionalSkipWins()
    {
        Assert.Ignore("sandbox down");
    }

    // Among two of a kind, the first.
    [Test]
    public void TheFirstRuntimeSkipWins()
    {
        Assert.Inconclusive("no rates published yet");
        Assert.Ignore("sandbox down");
    }
}
