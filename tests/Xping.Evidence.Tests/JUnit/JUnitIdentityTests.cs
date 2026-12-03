// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>How a testcase becomes an identity (Spec 020 §5).</summary>
public sealed class JUnitIdentityTests
{
    [Fact]
    public async Task ATestcaseWithoutANameIsSkippedWithXPD004()
    {
        ImportResult result = await JUnitSamples.ImportAsync("generic/gitlab.xml");

        Diagnostic[] skipped = [.. result.Diagnostics.Where(d => d.Code == DiagnosticCodes.ExecutionSkipped)];
        Assert.Equal(2, skipped.Length);

        // Counted among testcases, not executions: the repeated testcase before them expands to two
        // executions but is two testcases (§5.1).
        Assert.Equal("Testcase 6 was skipped: it has no name.", skipped[0].Message);
        Assert.Equal(24, skipped[0].Line);
        Assert.Equal("Testcase 7 was skipped: it has no name.", skipped[1].Message);
        Assert.Equal(DiagnosticSeverity.Warning, skipped[0].Severity);
        Assert.False(result.HasErrors);
        Assert.Equal(11, Assert.Single(result.Sessions).Executions.Count);
    }

    [Fact]
    public async Task ATestcaseInAClassSuiteUnderADllSuiteIsDotNet()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/dotnet-class-suites.xml");

        TestIdentity priced = Assert.Single(JUnitSamples.Named(session, "PricedItem(1,\"a\")")).Identity;
        Assert.Equal("Acme.Shop.Tests.CartTests.PricedItem", priced.FullyQualifiedName);
        Assert.Equal("1,\"a\"", priced.CaseId);
        Assert.Equal("Acme.Shop.Tests", priced.Assembly);
    }

    [Fact]
    public async Task AMissingClassnameFallsBackToTheSuiteNameButNeverToAPath()
    {
        TestSession gitlab = await JUnitSamples.SessionAsync("generic/gitlab.xml");
        TestSession dotNet = await JUnitSamples.SessionAsync("generic/dotnet-class-suites.xml");

        // In "orders", under "services/api": the nearest suite name.
        Assert.Equal("orders.has no classname", Assert.Single(JUnitSamples.Named(gitlab, "has no classname")).Identity.FullyQualifiedName);

        // Directly in "services/api", a path: past it to "acme".
        Assert.Equal("acme.health check", Assert.Single(JUnitSamples.Named(gitlab, "health check")).Identity.FullyQualifiedName);

        // Past the class suite, never to the binary.
        Assert.Equal("Acme.Shop.Tests.CartTests.AddsAnItem", Assert.Single(JUnitSamples.Named(dotNet, "AddsAnItem")).Identity.FullyQualifiedName);
    }

    [Fact]
    public async Task OnlyXunitsOwnWriterIsUnescaped()
    {
        // Rooted suite paths: xUnit's own writer, on Linux and on Windows.
        TestSession linux = await JUnitSamples.SessionAsync("xunit/v3-retry-1.xml");
        TestSession windows = await JUnitSamples.SessionAsync("generic/xunit-windows.xml");

        // A bare binary name: JunitXml.TestLogger, which doesn't escape.
        TestSession logger = await JUnitSamples.SessionAsync("junitxml-logger/xunit-v3.xml");

        Assert.Equal("2,\"b \\\"quoted\\\"\"", Assert.Single(JUnitSamples.Named(linux, "Acme.Shop.Tests.CartTests.PricedItem(qty: 2, sku: \\\"b \\\\\\\"quoted\\\\\\\"\\\")")).Identity.CaseId);
        Assert.Equal("2,\"b \\\"quoted\\\"\"", Assert.Single(JUnitSamples.Named(windows, "Acme.Shop.Tests.CartTests.PricedItem(qty: 2, sku: \\\"b \\\\\\\"quoted\\\\\\\"\\\")")).Identity.CaseId);
        Assert.Equal("2,\"b \\\"quoted\\\"\"", Assert.Single(JUnitSamples.Named(logger, "PricedItem(qty: 2, sku: \"b \\\"quoted\\\"\")")).Identity.CaseId);
    }

    [Fact]
    public async Task TheXunitV2ConsoleIsReadOutsideTheDotNetRules()
    {
        TestSession session = await JUnitSamples.SessionAsync("xunit/v2-console.xml");

        TestIdentity priced = Assert.Single(JUnitSamples.Named(session, "Acme.Shop.Tests.CartTests.PricedItem(qty: 1, sku: \\\"a\\\")")).Identity;
        Assert.Equal("Acme.Shop.Tests.CartTests.Acme.Shop.Tests.CartTests.PricedItem(qty: 1, sku: \\\"a\\\")", priced.FullyQualifiedName);
        Assert.Null(priced.CaseId);
        Assert.Null(priced.Assembly);
    }

    [Fact]
    public async Task OutsideADotNetSuiteATitleIsOneWholeName()
    {
        ImportResult result = await JUnitSamples.ImportAsync("generic/jest-titles.xml");
        TestSession session = Assert.Single(result.Sessions);

        TestIdentity once = Assert.Single(JUnitSamples.Named(session, "utils adds (once)")).Identity;
        TestIdentity twice = Assert.Single(JUnitSamples.Named(session, "utils adds (twice)")).Identity;
        Assert.Equal("fqn:utils adds (once).utils adds (once)", once.Key);
        Assert.Equal("fqn:utils adds (twice).utils adds (twice)", twice.Key);
        Assert.Null(once.CaseId);
        Assert.Null(twice.CaseId);
    }

    [Fact]
    public async Task AFileAttributeUnderTheRootBecomesTheSource()
    {
        TestSession gitlab = await JUnitSamples.SessionAsync("generic/gitlab.xml");
        TestSession mstest = await JUnitSamples.SessionAsync("junitxml-logger/mstest-4.xml");

        Assert.Equal("api/orders_test.go", Assert.Single(JUnitSamples.Named(gitlab, "creates an order")).Identity.Source!.File);
        Assert.Equal("tests/Acme.Shop.MSTest.Tests/CartTests.cs", JUnitSamples.Named(mstest, "AddsAnItem")[0].Identity.Source!.File);

        // Relative, and outside the root.
        Assert.Null(Assert.Single(JUnitSamples.Named(gitlab, "rejects an empty order")).Identity.Source);
        Assert.All(JUnitSamples.Named(gitlab, "retries the payment"), e => Assert.Null(e.Identity.Source));
    }

    [Fact]
    public async Task TheLineIsNeverRead()
    {
        TestSession gitlab = await JUnitSamples.SessionAsync("generic/gitlab.xml");
        TestSession mstest = await JUnitSamples.SessionAsync("junitxml-logger/mstest-4.xml");

        Assert.Null(Assert.Single(JUnitSamples.Named(gitlab, "creates an order")).Identity.Source!.Line);
        Assert.All(mstest.Executions, e => Assert.Null(e.Identity.Source!.Line));
    }

    [Fact]
    public async Task WithoutARepositoryRootThereIsNoSource()
    {
        ImportResult result = await JUnitSamples.Importer.ImportAsync(
            JUnitSamples.PathOf("generic/gitlab.xml"), JUnitSamples.Context(repositoryRoot: null), TestContext.Current.CancellationToken);

        Assert.All(Assert.Single(result.Sessions).Executions, e => Assert.Null(e.Identity.Source));
    }

    [Fact]
    public async Task AnUnsafeDisplayNameIsXPD006NotAnError()
    {
        ImportResult result = await JUnitSamples.ImportAsync("generic/dotnet-class-suites.xml");

        Diagnostic unsafeName = Assert.Single(result.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe);
        Assert.StartsWith("Acme.Shop.Tests.TextTests.Strings: a case's display name is cut short (truncated).", unsafeName.Message, StringComparison.Ordinal);
        Assert.False(result.HasErrors);
        Assert.All(
            Assert.Single(result.Sessions).Executions.Where(e => e.Identity.FullyQualifiedName == "Acme.Shop.Tests.TextTests.Strings"),
            e => Assert.Equal("fqn:Acme.Shop.Tests.TextTests.Strings", e.Identity.Key));
    }

    [Fact]
    public async Task AFingerprintFromTheLookupKeysTheTest()
    {
        ImportResult result = await JUnitSamples.ImportAsync("junitxml-logger/nunit-4.xml");
        TestSession session = Assert.Single(result.Sessions);

        TestIdentity adds = Assert.Single(JUnitSamples.Named(session, "AddsAnItem")).Identity;
        Assert.Equal("fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93", adds.Key);
        Assert.Equal(IdentityKeyKind.Fingerprint, adds.KeyKind);

        // An inherited test: the declaring name, and the class it ran on.
        TestIdentity inherited = Assert.Single(JUnitSamples.Named(session, "InheritedTest")).Identity;
        Assert.Equal("Acme.Shop.Tests.CartTestsBase.InheritedTest", inherited.FullyQualifiedName);
        Assert.Equal("Acme.Shop.Tests.DerivedCartTests", inherited.ConcreteClass);

        // A parameterized method's cases share its fingerprint.
        Assert.Equal("fp:7d41a0b2-5c3e-4e8f-b1a6-0f9c2d3e4b5a#1,\"a\"", Assert.Single(JUnitSamples.Named(session, "PricedItem(1,\"a\")")).Identity.Key);

        Diagnostic unfingerprinted = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.TestsWithoutFingerprint, unfingerprinted.Code);
        Assert.StartsWith("4 tests have no fingerprint", unfingerprinted.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheAssemblyComesFromTheDotNetSuiteAndTheTargetOnlyFromAPath()
    {
        TestSession logger = await JUnitSamples.SessionAsync("junitxml-logger/xunit-v3.xml");
        TestSession xunit = await JUnitSamples.SessionAsync("xunit/v3-retry-1.xml");
        TestSession gitlab = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        Assert.All(logger.Executions, e => Assert.Equal(("Acme.Shop.XunitV3.Tests", (string?)null), (e.Identity.Assembly, e.Target)));
        Assert.All(xunit.Executions, e => Assert.Equal(("Acme.Shop.XunitV3.Mtp.Tests", "net10.0"), (e.Identity.Assembly, e.Target)));
        Assert.All(gitlab.Executions, e => Assert.Equal((null, null), (e.Identity.Assembly, e.Target)));
    }
}
