using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NUnit.Framework;
using Xunit;

namespace Acme.Skips.Tests;

public class XunitCaseSkipTests
{
    public static IEnumerable<object[]> Rates => [[1], [2]];

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void InlineDataSkip(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [MemberData(nameof(Rates))]
    public void MemberDataSkip(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [ClassData(typeof(RateData))]
    public void ClassDataSkip(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [InlineData(1)]
    public void InlineDataExplicit(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [InlineData(1)]
    public void InlineDataSkipWhen(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [InlineData(1)]
    public void InlineDataSkipUnless(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [InlineData(1)]
    public void WholeTestSkipWins(int rate) => Xunit.Assert.True(rate > 0);
}

public class NUnitCaseSkipTests
{
    [TestCase(1)]
    [TestCase(2)]
    public void TestCaseIgnore(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2)]
    public void TestCaseIgnoreReason(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2)]
    public void TestCaseExplicit(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2)]
    public void TestCaseUntil(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2)]
    public void TestCaseExcludePlatform(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2)]
    public void TestCaseIncludePlatform(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);
}

[TestClass]
public class MSTestCaseSkipTests
{
    public static IEnumerable<object[]> Rates => [[1], [2]];

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void DataRowIgnore(int rate) => Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsTrue(rate > 0);

    [TestMethod]
    [DynamicData(nameof(Rates))]
    public void DynamicDataIgnore(int rate) => Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsTrue(rate > 0);
}
