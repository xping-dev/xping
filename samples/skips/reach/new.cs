using System;
using System.IO;
using NUnit.Framework;

namespace Acme.Skips.Tests;

public class ReachTests
{
    [Test]
    public void AtTheTop()
    {
        Assert.Ignore("sandbox down");
        Assert.That(Sandbox.IsUp, Is.True);
    }

    // A catch of another type doesn't catch the ignore.
    [Test]
    public void InATryBlock()
    {
        try
        {
            Assert.Ignore("sandbox down");
        }
        catch (IOException)
        {
            Sandbox.Reset();
        }
        finally
        {
            Sandbox.Reset();
        }
    }

    [Test]
    public void InAFinallyBlock()
    {
        try
        {
            Sandbox.Reset();
        }
        finally
        {
            Assert.Ignore("sandbox down");
        }
    }

    [Test]
    public void InAUsing()
    {
        using (var sandbox = Sandbox.Open())
        {
            Assert.Ignore("sandbox down");
        }
    }

    [Test]
    public void UnderAnIf()
    {
        if (!Sandbox.IsUp)
            Assert.Ignore("sandbox down");
    }

    [Test]
    public void UnderAnElse()
    {
        if (Sandbox.IsUp)
            Sandbox.Reset();
        else
            Assert.Ignore("sandbox down");
    }

    [Test]
    public void InASwitch()
    {
        switch (Sandbox.State)
        {
            case "down":
                Assert.Ignore("sandbox down");
                break;
        }
    }

    [Test]
    public void InALoop()
    {
        foreach (var region in Sandbox.Regions)
            Assert.Ignore("a region " + "is down");
    }

    [Test]
    public void InACatch()
    {
        try
        {
            Sandbox.Reset();
        }
        catch (IOException)
        {
            Assert.Ignore("sandbox down");
        }
    }

    [Test]
    public void InALambda()
    {
        Sandbox.OnDown(() => Assert.Ignore("sandbox down"));
    }

    [Test]
    public void InALocalFunction()
    {
        Check();

        void Check() => Assert.Ignore("sandbox down");
    }

    [Test]
    public void InAConditionalExpression()
    {
        int port = Sandbox.IsUp ? Sandbox.Port : throw new IgnoreException("sandbox down");
        Assert.That(port, Is.Positive);
    }

    [Test]
    public void UnderAnAnd()
    {
        bool reachable = Sandbox.IsUp && (Sandbox.Url ?? throw new IgnoreException("no sandbox url")) is not null;
        Assert.That(reachable, Is.True);
    }

    [Test]
    public void ExpressionBodied() => Assert.Ignore("sandbox down");

    // The catch swallows the ignore: the test runs.
    [Test]
    public void SwallowedByAnExceptionCatch()
    {
        try
        {
            Assert.Ignore("never");
        }
        catch (Exception)
        {
        }
    }

    // A filtered catch may let it through.
    [Test]
    public void CaughtWithAFilter()
    {
        try
        {
            Assert.Ignore("sandbox down");
        }
        catch (Exception e) when (e.Message.Length == 0)
        {
        }
    }
}
