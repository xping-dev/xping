using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Acme.Skips.Tests;

public class ReachTests
{
    [Test]
    public void AtTheTop() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InATryBlock() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InAFinallyBlock() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InAUsing() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void UnderAnIf() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void UnderAnElse() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InASwitch() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InALoop() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InACatch() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InALambda() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InALocalFunction() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void InAConditionalExpression() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void UnderAnAnd() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ExpressionBodied() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void SwallowedByAnExceptionCatch() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void CaughtWithAFilter() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ViaAHelperWithATopLevelSkip() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ViaAHelperWithASkipUnderAnIf() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ViaAHelperCalledUnderAnIf() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ViaAHelperCalledInASwallowingTry() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public async Task ViaAnAwaitedHelper() => Assert.That(await Sandbox.IsUpAsync(), Is.True);

    [Test]
    public void ViaANestedHelper() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ViaAnAsyncHelperNotAwaited() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ViaAnAsyncVoidHelper() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void ViaAnAsyncHelperDroppedByAnArrow() => Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public async Task ViaAnAsyncHelperDroppedByAnAsyncArrow() => Assert.That(await Sandbox.IsUpAsync(), Is.True);

    [Test]
    public void ViaAnAsyncHelperReturnedByAnArrow() => Assert.That(Sandbox.IsUp, Is.True);
}

public class XunitReachTests
{
    [SkippableFact]
    public void ViaAHelperWithALiteralCondition() => Xunit.Assert.True(Sandbox.IsUp);
}
