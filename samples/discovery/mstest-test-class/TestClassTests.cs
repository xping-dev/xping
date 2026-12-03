using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Acme.Discovery.MSTestClass;

// No [TestClass]: MSTest never runs it.
public class NoTestClass
{
    [TestMethod]
    public void RunsNowhere() { }
}

// A base class needs no marker; its tests run on each marked class derived from it.
public abstract class TestBase
{
    [TestMethod]
    public void Inherited() { }
}

[TestClass]
public class Derived : TestBase
{
    [TestMethod]
    public void Own() { }
}

public class DerivedWithoutMarker : TestBase
{
}

[TestClass]
public partial class SplitTests
{
    [TestMethod]
    public void InTheMarkedPart() { }
}

public partial class SplitTests
{
    [TestMethod]
    public void InTheOtherPart() { }
}
