// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Identity;

public sealed class IdentityKeysTests
{
    private const string Fingerprint = "3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93";

    [Fact]
    public void AFingerprintKeysTheTest()
    {
        TestIdentity identity = Identity("Shop.Tests.CartTests.AddsItem", Fingerprint);

        Assert.Equal("fp:" + Fingerprint, identity.Key);
        Assert.Equal(IdentityKeyKind.Fingerprint, identity.KeyKind);
        Assert.Equal(Fingerprint, identity.Fingerprint);
        Assert.Equal("fp:" + Fingerprint + "#10.5,\"EUR\"", Identity("Shop.Tests.CartTests.AddsItem", Fingerprint, caseId: "10.5,\"EUR\"").Key);
    }

    [Fact]
    public void ATestWithoutAFingerprintIsKeyedByItsRunName()
    {
        TestIdentity identity = Identity("Shop.Tests.CartTests.AddsItem");

        Assert.Equal("fqn:Shop.Tests.CartTests.AddsItem", identity.Key);
        Assert.Equal(IdentityKeyKind.Fqn, identity.KeyKind);
        Assert.Null(identity.Fingerprint);
        Assert.Equal("fqn:Shop.Tests.CartTests.AddsItem#10.5,\"EUR\"", Identity("Shop.Tests.CartTests.AddsItem", caseId: "10.5,\"EUR\"").Key);

        // Inherited: the run name is the class it ran on plus the method, not the declaring name.
        Assert.Equal(
            "fqn:Shop.Tests.SqlCartTests.AddsItem",
            Identity("Shop.Tests.CartTestsBase.AddsItem", concreteClass: "Shop.Tests.SqlCartTests").Key);
    }

    [Fact]
    public void AFingerprintSurvivesARename() =>
        Assert.Equal(
            Identity("Shop.Tests.CartTests.AddsItem", Fingerprint, caseId: "1").Key,
            Identity("Shop.Tests.BasketTests.Adds", Fingerprint, caseId: "1").Key);

    [Fact]
    public void AnInheritedFingerprintedTestGetsOneKeyPerConcreteClass()
    {
        string sql = Identity("Shop.Tests.CartTestsBase.AddsItem", Fingerprint, "Shop.Tests.SqlCartTests").Key;
        string memory = Identity("Shop.Tests.CartTestsBase.AddsItem", Fingerprint, "Shop.Tests.MemoryCartTests").Key;
        string declaring = Identity("Shop.Tests.CartTestsBase.AddsItem", Fingerprint).Key;

        Assert.Equal("fp:" + Fingerprint + "@Shop.Tests.SqlCartTests", sql);
        Assert.Equal("fp:" + Fingerprint + "@Shop.Tests.MemoryCartTests#2", Identity("Shop.Tests.CartTestsBase.AddsItem", Fingerprint, "Shop.Tests.MemoryCartTests", "2").Key);
        Assert.Equal(3, new[] { sql, memory, declaring }.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void AnInheritedTestKeysTheSameWithOrWithoutTheLookup()
    {
        // With the declaring class (from the lookup or the SDK) the FQN is the base's and the
        // concrete class is set; without it the FQN is the run name. The run name, and so the key,
        // is the same.
        Assert.Equal(
            Identity("Shop.Tests.SqlCartTests.AddsItem").Key,
            Identity("Shop.Tests.CartTestsBase.AddsItem", concreteClass: "Shop.Tests.SqlCartTests").Key);
        Assert.Equal(
            Identity("Shop.Tests.SqlCartTests.AddsItem", caseId: "1").Key,
            Identity("Shop.Tests.CartTestsBase.AddsItem", concreteClass: "Shop.Tests.SqlCartTests", caseId: "1").Key);
        Assert.Equal(
            Identity("Acme.Shop.Tests.GenericFixture<Int32>.Test").Key,
            Identity("Acme.Shop.Tests.GenericFixture`1.Test", concreteClass: "Acme.Shop.Tests.GenericFixture<Int32>").Key);
    }

    [Fact]
    public void KeyPartsAreEscapedSoNoTwoIdentitiesShareAKey()
    {
        TestIdentity[] identities =
        [
            Identity("A.B", "x@y"),
            Identity("Y.B", "x", "y"),
            Identity("A.B", "x#y"),
            Identity("A.B", "x", caseId: "y"),
            Identity("A.B", @"x\"),
            Identity("A.B", @"x\", caseId: "y"),
            Identity("A.B", @"x\#y"),
            Identity("A.B", @"x\@y"),
            Identity("Y.B", @"x\", "y"),
            Identity("C@D.M", "x"),
            Identity("Y.M", "x", "C@D"),
            Identity("Y.M", "x@C", "D"),
            Identity("A.M#1"),
            Identity("A.M", caseId: "1"),
            Identity(@"A.M\#1"),
            Identity(@"A.M\", caseId: "1"),
        ];

        string[] keys = [.. identities.Select(i => i.Key)];

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(@"fp:x\@y", identities[0].Key);
        Assert.Equal("fp:x@y", identities[1].Key);
        Assert.Equal(@"fp:x\\\#y", identities[6].Key);
        Assert.Equal(@"fqn:A.M\#1", identities[12].Key);
    }

    [Theory]
    [InlineData("fp:X", "fp:X")]
    [InlineData("fp:X@C", "fp:X")]
    [InlineData("fp:X#1", "fp:X")]
    [InlineData("fp:X@C#1", "fp:X")]
    [InlineData("fp:X#a@b", "fp:X")]
    [InlineData(@"fp:x\@y@C", @"fp:x\@y")]
    [InlineData(@"fp:x\#y#1", @"fp:x\#y")]
    [InlineData(@"fp:x\\@C", @"fp:x\\")]
    [InlineData("fqn:A.B.M", "fqn:A.B.M")]
    [InlineData("fqn:A.B.M#1", "fqn:A.B.M")]
    [InlineData(@"fqn:C\@D.M#1", @"fqn:C\@D.M")]
    [InlineData(@"fqn:A.M\#1", @"fqn:A.M\#1")]
    public void DeclarationKeyDropsClassAndCase(string key, string expected) =>
        Assert.Equal(expected, IdentityKeys.DeclarationKey(key));

    [Fact]
    public void DeclarationKeyMatchesTheKeyBuiltWithoutClassOrCase()
    {
        Assert.Equal(
            IdentityKeys.ForFingerprint("x@y", null, null),
            IdentityKeys.DeclarationKey(IdentityKeys.ForFingerprint("x@y", "C@D", "1#2")));
        Assert.Equal(
            IdentityKeys.ForRunName("C@D.M", null),
            IdentityKeys.DeclarationKey(IdentityKeys.ForRunName("C@D.M", "a@b")));
    }

    private static TestIdentity Identity(string fullyQualifiedName, string? fingerprint = null, string? concreteClass = null, string? caseId = null) =>
        new TestIdentityBuilder()
            .WithFullyQualifiedName(fullyQualifiedName)
            .WithFingerprint(fingerprint)
            .WithConcreteClass(concreteClass)
            .WithCaseId(caseId, CaseIdSource.Producer)
            .Build();
}
