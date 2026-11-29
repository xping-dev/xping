// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Identity.Internals;
using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Identity;

public sealed class TestIdentityGeneratorTests
{
    private readonly ITestIdentityGenerator _generator = new TestIdentityGenerator();

    [Fact]
    public void ATestWithoutAFingerprintIsKeyedByItsName()
    {
        TestIdentity identity = _generator.Generate("Shop.Tests.CartTests.AddsItem", "Shop.Tests");

        Assert.Equal("Shop.Tests.CartTests.AddsItem", identity.Key);
        Assert.Equal(IdentityKeyKind.Fqn, identity.KeyKind);
        Assert.Null(identity.Fingerprint);
        Assert.Equal("Shop.Tests", identity.Assembly);
    }

    [Fact]
    public void AFingerprintIsKeptAsWrittenAndKeysTheTest()
    {
        TestIdentity identity = _generator.Generate("Shop.Tests.CartTests.AddsItem", "Shop.Tests", testFingerprint: "cart-adds-item");

        Assert.Equal("cart-adds-item", identity.Key);
        Assert.Equal(IdentityKeyKind.Fingerprint, identity.KeyKind);
        Assert.Equal("cart-adds-item", identity.Fingerprint);
    }

    [Fact]
    public void AFingerprintSurvivesARename()
    {
        TestIdentity before = _generator.Generate("Shop.Tests.CartTests.AddsItem", "Shop.Tests", testFingerprint: "cart-adds-item");
        TestIdentity after = _generator.Generate("Shop.Tests.BasketTests.Adds", "Shop.Tests", testFingerprint: "cart-adds-item");

        Assert.Equal(before.Key, after.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ABlankFingerprintIsAbsent(string? fingerprint)
    {
        TestIdentity identity = _generator.Generate("Shop.Tests.CartTests.AddsItem", "Shop.Tests", testFingerprint: fingerprint);

        Assert.Null(identity.Fingerprint);
        Assert.Equal(IdentityKeyKind.Fqn, identity.KeyKind);
    }

    [Fact]
    public void ParametersBecomeTheCaseIdAndPartOfTheKey()
    {
        TestIdentity identity = _generator.Generate("Shop.Tests.CartTests.AddsItem", "Shop.Tests", [2, "x", null], testFingerprint: "cart");

        Assert.Equal("2,x,null", identity.CaseId);
        Assert.Equal(CaseIdSource.Producer, identity.CaseIdSource);
        Assert.Equal("cart#case:2,x,null", identity.Key);
    }

    [Fact]
    public void TwoCasesOfOneTestGetDifferentKeys() =>
        Assert.NotEqual(
            _generator.Generate("Shop.Tests.CartTests.AddsItem", "Shop.Tests", [1]).Key,
            _generator.Generate("Shop.Tests.CartTests.AddsItem", "Shop.Tests", [2]).Key);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ABlankAssemblyIsRecordedAsAbsent(string? assembly) =>
        Assert.Null(_generator.Generate("Shop.Tests.CartTests.AddsItem", assembly).Assembly);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void ABlankNameIsRefused(string? name) =>
        Assert.Throws<ArgumentNullException>(() => _generator.Generate(name!, "Shop.Tests"));

    [Fact]
    public void TheDisplayNameIsRawAndNeverInvented()
    {
        Assert.Equal("Adds item (2)", _generator.Generate("A.B", "A", [2], displayName: "Adds item (2)").DisplayName);
        Assert.Null(_generator.Generate("A.B", "A", [2]).DisplayName);
    }

    [Fact]
    public void TheSourceFileUsesForwardSlashes()
    {
        TestIdentity identity = _generator.Generate("A.B", "A", sourceFile: @"tests\Shop.Tests\CartTests.cs", sourceLineNumber: 12);

        Assert.Equal(new SourceLocation { File = "tests/Shop.Tests/CartTests.cs", Line = 12 }, identity.Source);
    }

    [Fact]
    public void CaseIdsAreFormattedInvariantly()
    {
        object?[] parameters =
        [
            1.5, 2.5f, 3m, true, -4L, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Guid.Parse("3f2b8c1e-6d4a-4e7b-9a10-2c5d8e9f0a11"), new[] { 1, 2 }, "text",
        ];

        Assert.Equal(
            "1.5,2.5,3,true,-4,2026-01-02T03:04:05.0000000Z,3f2b8c1e-6d4a-4e7b-9a10-2c5d8e9f0a11,[1,2],text",
            _generator.FormatCaseId(parameters));
    }
}
