using System;
using System.IO;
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
}
