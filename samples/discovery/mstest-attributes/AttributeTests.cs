using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Acme.Discovery.MSTest;

[TestClass]
public class AttributeTests
{
    [TestInitialize]
    public void Init() { }

    [TestMethod]
    public void PlainTestMethod() { }

    [DataTestMethod]
    [DataRow(1)]
    public void DataRows(int value) { }

    [STATestMethod]
    public void Sta() { }

    [UITestMethod]
    public void UI() { }

    [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
    public void QualifiedTestMethod() { }

    [global::Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute]
    public void GlobalSuffixedTestMethod() { }
}

[STATestClass]
public class StaClassTests
{
    [TestMethod]
    public void RunsOnAnStaClass() { }
}

public record struct TestMethodInARecordStruct
{
    [TestMethod]
    public void NotATest() { }
}
