// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.Trx;

/// <summary>How a result joins its definition and becomes an identity (Spec 021 §5).</summary>
public sealed class TrxIdentityTests
{
    [Fact]
    public async Task AResultWithoutADefinitionIsSkippedWithXPD004()
    {
        ImportResult result = await TrxSamples.ImportAsync("generic/definitions.trx");

        Diagnostic skipped = Assert.Single(result.Diagnostics, d => d.Message.StartsWith("Result 1 ", StringComparison.Ordinal));
        Assert.Equal("Result 1 was skipped: it names no test definition.", skipped.Message);
        Assert.Equal(DiagnosticCodes.ExecutionSkipped, skipped.Code);
        Assert.Equal(DiagnosticSeverity.Warning, skipped.Severity);
        Assert.Equal(15, skipped.Line);
        Assert.False(result.HasErrors);
        Assert.Empty(TrxSamples.Named(Assert.Single(result.Sessions), "NamesNoDefinition"));
    }

    [Fact]
    public async Task ADefinitionIdGivenTwiceWithDifferentMethodsSkipsItsResults()
    {
        ImportResult definitions = await TrxSamples.ImportAsync("generic/definitions.trx");
        ImportResult storage = await TrxSamples.ImportAsync("generic/storage.trx");

        Assert.Contains(definitions.Diagnostics, d => d.Message == "Result 2 was skipped: its test definition is given twice, differently.");
        Assert.Empty(TrxSamples.Named(definitions.Sessions[0], "DefinedTwiceDifferently"));

        // Under the storage fallback, two storages differ too.
        Assert.Contains(storage.Diagnostics, d => d.Message == "Result 1 was skipped: its test definition is given twice, differently.");
    }

    [Fact]
    public async Task AnIdenticalDuplicateDefinitionIsRead()
    {
        // Its result names it in upper case: ids are GUIDs, compared ignoring case.
        TestSession session = await TrxSamples.SessionAsync("generic/definitions.trx");

        Assert.Equal("Acme.Shop.Tests.CartTests.DefinedTwiceAlike", Assert.Single(TrxSamples.Named(session, "DefinedTwiceAlike")).Identity.FullyQualifiedName);
    }

    [Fact]
    public async Task ADefinitionWithoutAMethodSkipsItsResults()
    {
        ImportResult result = await TrxSamples.ImportAsync("generic/definitions.trx");

        Assert.Contains(result.Diagnostics, d => d.Message == "Result 4 was skipped: its test definition names no test method.");
        Assert.Contains(result.Diagnostics, d => d.Message == "Result 5 was skipped: its test definition names no test method.");
    }

    [Fact]
    public async Task TheMethodComesFromTheDefinitionAndTheCaseFromTheTestName()
    {
        TestSession mstest = await TrxSamples.SessionAsync("vstest-mstest4/cart.trx");
        TestSession xunit = await TrxSamples.SessionAsync("vstest-xunit-v2/cart.trx");

        TestIdentity priced = Assert.Single(TrxSamples.Named(mstest, "PricedItem (1,\"a\")")).Identity;
        Assert.Equal(("Acme.Shop.Tests.CartTests.PricedItem", "1,\"a\""), (priced.FullyQualifiedName, priced.CaseId));

        // xUnit names the class in testName; the definition names it apart.
        TestIdentity xunitPriced = Assert.Single(TrxSamples.Named(xunit, "Acme.Shop.Tests.CartTests.PricedItem(qty: 1, sku: \"a\")")).Identity;
        Assert.Equal(("Acme.Shop.Tests.CartTests.PricedItem", "1,\"a\""), (xunitPriced.FullyQualifiedName, xunitPriced.CaseId));
    }

    [Theory]
    [InlineData("vstest-nunit4/cart.trx")]
    [InlineData("mtp-nunit4/retry-1.trx")]
    public async Task NUnitsCaseInTheMethodNameIsDropped(string report)
    {
        // VSTest writes the case in TestMethod name, MTP the bare method: both read alike.
        TestSession session = await TrxSamples.SessionAsync(report);

        TestIdentity priced = Assert.Single(TrxSamples.Named(session, "PricedItem(1,\"a\")")).Identity;
        Assert.Equal(("Acme.Shop.Tests.CartTests.PricedItem", "1,\"a\""), (priced.FullyQualifiedName, priced.CaseId));
    }

    [Fact]
    public async Task TheAssemblyAndTargetComeFromTheCodeBase()
    {
        TestSession session = await TrxSamples.SessionAsync("vstest-mstest4/cart.trx");

        // The codeBase keeps the case; VSTest lowercases storage.
        Assert.All(session.Executions, e => Assert.Equal(("Acme.Shop.MSTest.Tests", "net10.0"), (e.Identity.Assembly, e.Target)));
    }

    [Fact]
    public async Task StorageIsTheFallbackOnlyWhenNoDefinitionHasACodeBase()
    {
        TestSession storage = await TrxSamples.SessionAsync("generic/storage.trx");
        TestSession partial = await TrxSamples.SessionAsync("generic/partial-codebase.trx");

        TestExecution fromStorage = Assert.Single(TrxSamples.Named(storage, "AddsAnItem"));
        Assert.Equal(("acme.shop.tests", "net8.0"), (fromStorage.Identity.Assembly, fromStorage.Target));

        TestExecution codeBase = Assert.Single(TrxSamples.Named(partial, "HasCodeBase"));
        Assert.Equal(("Acme.Shop.Tests", "net8.0"), (codeBase.Identity.Assembly, codeBase.Target));
        TestExecution storageOnly = Assert.Single(TrxSamples.Named(partial, "HasStorageOnly"));
        Assert.Equal((null, null), (storageOnly.Identity.Assembly, storageOnly.Target));
    }

    [Fact]
    public async Task AFingerprintFromTheLookupKeysTheTest()
    {
        TestSession session = await TrxSamples.SessionAsync("vstest-nunit4/cart.trx");

        TestIdentity adds = Assert.Single(TrxSamples.Named(session, "AddsAnItem")).Identity;
        Assert.Equal(("fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93", IdentityKeyKind.Fingerprint), (adds.Key, adds.KeyKind));

        TestIdentity inherited = Assert.Single(TrxSamples.Named(session, "InheritedTest")).Identity;
        Assert.Equal("Acme.Shop.Tests.CartTestsBase.InheritedTest", inherited.FullyQualifiedName);
        Assert.Equal("Acme.Shop.Tests.DerivedCartTests", inherited.ConcreteClass);
    }

    [Fact]
    public async Task TrxNamesNoSource()
    {
        foreach (string report in TrxSamples.Reports())
            Assert.All((await TrxSamples.SessionAsync(report)).Executions, e => Assert.Null(e.Identity.Source));
    }
}
