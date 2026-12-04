using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Acme.Skips.Tests;

[TestClass]
public class MSTestSkipTests
{
    [TestMethod]
    public void IgnoreBare() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void IgnoreWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void IgnoreMessageProperty() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void OSCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void OSConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void CICondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void CIConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void ArchitectureCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void ArchitectureConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void ExecutableCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void ExecutableConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void MemberCondition() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void MemberConditionWithAMessage() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void InconclusiveWithAFormatString() => Assert.IsTrue(Sandbox.IsUp);

    [TestMethod]
    public void ThrowAssertInconclusiveException() => Assert.IsTrue(Sandbox.IsUp);
}

[TestClass]
public class IgnoredClassTests
{
    [TestMethod]
    public void InheritsTheClassIgnore() => Assert.IsTrue(Sandbox.IsUp);
}

[TestClass]
public class SandboxTestsBase
{
    [TestMethod]
    public void RunsThroughTheDerivedClass() => Assert.IsTrue(Sandbox.IsUp);
}

[TestClass]
public class SandboxTests : SandboxTestsBase
{
}
