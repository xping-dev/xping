using Microsoft.VisualStudio.TestTools.UnitTesting;
using NUnit.Framework;
using Xunit;

namespace Acme.Skips.Tests;

public class XunitNotSkipTests
{
    // A constructor is not part of one test.
    public XunitNotSkipTests()
    {
        Skip.If(Sandbox.IsDown, "sandbox down");
    }

    // A trait alone skips nothing; a CI filter is pipeline config.
    [Fact, Trait("Category", "Slow")]
    public void TraitCategory() => Xunit.Assert.True(Sandbox.IsUp);

    // NUnit's Ignore on an xUnit test: the wrong framework.
    [Fact, Ignore("not read")]
    public void NUnitIgnoreOnAnXunitTest() => Xunit.Assert.True(Sandbox.IsUp);

    [Fact]
    public void CallsASameFileMethodNamedSkip()
    {
        Skip("not a skip");
        Xunit.Assert.True(Sandbox.IsUp);
    }

    private static void Skip(string note) => Sandbox.Log(note);
}

public class NUnitNotSkipTests
{
    // Set-up is not part of one test.
    [SetUp]
    public void SetUp()
    {
        NUnit.Framework.Assert.Ignore("sandbox down");
    }

    [Test]
    public void PassesEarly()
    {
        NUnit.Framework.Assert.Pass("nothing to check");
    }

    [Test, Category("Slow")]
    public void Category() => NUnit.Framework.Assert.That(Sandbox.IsUp, Is.True);
}

[TestClass]
public class MSTestNotSkipTests
{
    [TestMethod, TestCategory("Slow")]
    public void TestCategory() => Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsTrue(Sandbox.IsUp);
}
