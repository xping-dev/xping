using NUnit.Framework;

namespace Acme.Discovery.NUnit;

[TestFixture]
public class AttributeTests
{
    private static readonly int[] Cases = [1, 2];

    [SetUp]
    public void Init() { }

    [Test]
    public void PlainTest() { }

    [TestCase(1)]
    [TestCase(2)]
    public void Case(int value) { }

    [TestCaseSource(nameof(Cases))]
    public void Source(int value) { }

    [Theory]
    public void TheoryWithDatapoints(int value) { }

    [Combinatorial]
    public void AllCombinations([Values(1, 2)] int a, [Values("x", "y")] string b) { }

    [Pairwise]
    public void Pairs([Values(1, 2)] int a, [Values("x", "y")] string b) { }

    [Sequential]
    public void InSequence([Values(1, 2)] int a, [Values("x", "y")] string b) { }

    [NUnit.Framework.Test]
    public void QualifiedTest() { }

    [global::NUnit.Framework.TestAttribute]
    public void GlobalSuffixedTest() { }
}

// The fixture attribute is optional.
public class WithoutAFixture
{
    [Test]
    public void RunsAnyway() { }
}

public struct TestInAStruct
{
    [Test]
    public void NotATest() { }
}
