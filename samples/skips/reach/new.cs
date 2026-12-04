using System;
using System.IO;
using System.Threading.Tasks;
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

    // Spec 015 §9: a same-file helper's skip is the test's, with its span in the helper.
    [Test]
    public void ViaAHelperWithATopLevelSkip()
    {
        IgnoreSandbox("sandbox down");
    }

    [Test]
    public void ViaAHelperWithASkipUnderAnIf()
    {
        IgnoreWhenDown();
    }

    [Test]
    public void ViaAHelperCalledUnderAnIf()
    {
        if (!Sandbox.IsUp)
            IgnoreSandbox("sandbox down");
    }

    // The catch at the call site swallows the helper's ignore: the test runs.
    [Test]
    public void ViaAHelperCalledInASwallowingTry()
    {
        try
        {
            IgnoreSandbox("never");
        }
        catch (Exception)
        {
        }
    }

    [Test]
    public async Task ViaAnAwaitedHelper()
    {
        await IgnoreSandboxAsync().ConfigureAwait(false);
    }

    // One level: the helper's own call to another helper is not followed.
    [Test]
    public void ViaANestedHelper()
    {
        IgnoreThroughAnotherHelper();
    }

    private static void IgnoreSandbox(string reason)
    {
        Assert.Ignore(reason);
    }

    private static void IgnoreWhenDown()
    {
        if (!Sandbox.IsUp)
            Assert.Ignore("sandbox down");
    }

    private static async Task IgnoreSandboxAsync()
    {
        await Sandbox.ResetAsync();
        Assert.Ignore("sandbox down");
    }

    private static void IgnoreThroughAnotherHelper()
    {
        IgnoreSandbox("sandbox down");
    }

    // The ignore goes into the Task nobody awaits: the test runs.
    [Test]
    public void ViaAnAsyncHelperNotAwaited()
    {
        IgnoreSandboxAsync();
    }

    // An async void helper's exception never reaches its caller: the test runs.
    [Test]
    public void ViaAnAsyncVoidHelper()
    {
        IgnoreSandboxInBackground();
    }

    private static async void IgnoreSandboxInBackground()
    {
        await Sandbox.ResetAsync();
        Assert.Ignore("sandbox down");
    }

    // A void `=>` body drops the Task: the test runs.
    [Test]
    public void ViaAnAsyncHelperDroppedByAnArrow() => IgnoreSandboxAsync();

    // An async `=>` body drops it too.
    [Test]
    public async Task ViaAnAsyncHelperDroppedByAnAsyncArrow() => IgnoreSandboxAsync();

    // A Task-returning `=>` body hands the Task back to the runner.
    [Test]
    public Task ViaAnAsyncHelperReturnedByAnArrow() => IgnoreSandboxAsync();
}

public class XunitReachTests
{
    // The literal argument is substituted before `Skip.If` reads its condition.
    [SkippableFact]
    public void ViaAHelperWithALiteralCondition()
    {
        SkipOn(true);
    }

    private static void SkipOn(bool flag)
    {
        Skip.If(flag, "sandbox down");
    }
}
