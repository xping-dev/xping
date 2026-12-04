using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Acme.Skips.Tests;

[TestClass]
public class MSTestSkipTests
{
    public static bool HasSandbox => Sandbox.IsUp;

    [TestMethod, Ignore]
    public void IgnoreBare() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, Ignore("flaky on CI")]
    public void IgnoreWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, Ignore(IgnoreMessage = "flaky on CI")]
    public void IgnoreMessageProperty() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, OSCondition(OperatingSystems.Windows)]
    public void OSCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, OSCondition(ConditionMode.Exclude, OperatingSystems.Linux, IgnoreMessage = "no registry on Linux")]
    public void OSConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, CICondition(ConditionMode.Exclude)]
    public void CICondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, CICondition(ConditionMode.Exclude, IgnoreMessage = "too slow on CI")]
    public void CIConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, ArchitectureCondition(Architecture.X64)]
    public void ArchitectureCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, ArchitectureCondition(Architecture.X64, IgnoreMessage = "x64 only")]
    public void ArchitectureConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, ExecutableCondition("docker")]
    public void ExecutableCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, ExecutableCondition("docker", IgnoreMessage = "needs docker")]
    public void ExecutableConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, MemberCondition(nameof(HasSandbox))]
    public void MemberCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod, MemberCondition(nameof(HasSandbox), IgnoreMessage = "needs the sandbox")]
    public void MemberConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    // A format string is the reason as written.
    [TestMethod]
    public void InconclusiveWithAFormatString()
    {
        Assert.Inconclusive("down: {0}", Sandbox.Host);
    }

    [TestMethod]
    public void ThrowAssertInconclusiveException()
    {
        throw new AssertInconclusiveException("no data yet");
    }
}

[TestClass, Ignore("the whole class waits for the sandbox")]
public class IgnoredClassTests
{
    [TestMethod]
    public void InheritsTheClassIgnore() => Assert.IsTrue(Sandbox.IsUp);
}

// The base lost its [TestClass]; its derived class keeps one, so the test still runs.
public class SandboxTestsBase
{
    [TestMethod]
    public void RunsThroughTheDerivedClass() => Assert.IsTrue(Sandbox.IsUp);
}

[TestClass]
public class SandboxTests : SandboxTestsBase
{
}
