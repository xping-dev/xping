using Microsoft.VisualStudio.TestTools.UnitTesting;
using NUnit.Framework;
using Xunit;

namespace Acme.Skips.Tests;

public class XunitNotSkipTests
{
    [Fact]
    public void TraitCategory() => Xunit.Assert.True(Sandbox.IsUp);

    [Fact]
    public void NUnitIgnoreOnAnXunitTest() => Xunit.Assert.True(Sandbox.IsUp);

    [Fact]
    public void CallsASameFileMethodNamedSkip() => Xunit.Assert.True(Sandbox.IsUp);
}

public class NUnitNotSkipTests
{
    [Test]
    public void PassesEarly() => NUnit.Framework.Assert.That(Sandbox.IsUp, Is.True);

    [Test]
    public void Category() => NUnit.Framework.Assert.That(Sandbox.IsUp, Is.True);
}

[TestClass]
public class MSTestNotSkipTests
{
    [TestMethod]
    public void TestCategory() => Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsTrue(Sandbox.IsUp);
}
