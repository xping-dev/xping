using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NUnit.Framework;
using Xunit;

namespace Acme.Skips.Tests;

// SkippableTheory, not Theory: this file's NUnit TestCase makes a bare Theory NUnit's (Spec 012 §4.3).
public class XunitCaseSkipTests
{
    public static IEnumerable<object[]> Rates => [[1], [2]];

    public static bool SandboxUp => Sandbox.IsUp;

    public static bool SandboxDown => !Sandbox.IsUp;

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2, Skip = "flaky on CI")]
    public void InlineDataSkip(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [MemberData(nameof(Rates), Skip = "the rates are stale")]
    public void MemberDataSkip(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [ClassData(typeof(RateData), Skip = "the rates are stale")]
    public void ClassDataSkip(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [InlineData(1, Explicit = true)]
    public void InlineDataExplicit(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [InlineData(1, Skip = "needs the sandbox", SkipWhen = nameof(SandboxDown))]
    public void InlineDataSkipWhen(int rate) => Xunit.Assert.True(rate > 0);

    [SkippableTheory]
    [InlineData(1, Skip = "needs the sandbox", SkipUnless = nameof(SandboxUp))]
    public void InlineDataSkipUnless(int rate) => Xunit.Assert.True(rate > 0);

    // The whole-test skip wins over the case skip.
    [SkippableTheory(Skip = "the whole test")]
    [InlineData(1, Skip = "one case")]
    public void WholeTestSkipWins(int rate) => Xunit.Assert.True(rate > 0);
}

public class NUnitCaseSkipTests
{
    [TestCase(1)]
    [TestCase(2, Ignore = "flaky on CI")]
    public void TestCaseIgnore(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2, IgnoreReason = "flaky on CI")]
    public void TestCaseIgnoreReason(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2, Explicit = true, Reason = "slow")]
    public void TestCaseExplicit(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2, Ignore = "until the fix ships", Until = "2027-01-01")]
    public void TestCaseUntil(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2, ExcludePlatform = "Linux")]
    public void TestCaseExcludePlatform(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);

    [TestCase(2, IncludePlatform = "Win")]
    public void TestCaseIncludePlatform(int rate) => NUnit.Framework.Assert.That(rate, Is.Positive);
}

[TestClass]
public class MSTestCaseSkipTests
{
    public static IEnumerable<object[]> Rates => [[1], [2]];

    [TestMethod]
    [DataRow(1)]
    [DataRow(2, IgnoreMessage = "flaky on CI")]
    public void DataRowIgnore(int rate) => Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsTrue(rate > 0);

    [TestMethod]
    [DynamicData(nameof(Rates), IgnoreMessage = "the rates are stale")]
    public void DynamicDataIgnore(int rate) => Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsTrue(rate > 0);
}
