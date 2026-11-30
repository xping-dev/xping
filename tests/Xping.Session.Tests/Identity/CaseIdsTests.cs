// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Session.Identity;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Identity;

public sealed class CaseIdsTests
{
    // Spec 002 §5.1's table.
    [Theory]
    [InlineData("Acme.Shop.Tests.ParamTests.Multi(a: 1, b: \"two\", c: 3.5)", DisplayNameEscaping.None, "1,\"two\",3.5")]
    [InlineData("Multi(a: 1, b: \"two\", c: 3,5)", DisplayNameEscaping.None, "1,\"two\",3.5")]
    [InlineData("Priced item(qty: 1, sku: \\\"a\\\")", DisplayNameEscaping.Backslash, "1,\"a\"")]
    [InlineData("Multi(1,\"two\",3.5d)", DisplayNameEscaping.None, "1,\"two\",3.5d")]
    [InlineData("Multi (1,\"two\",3.5)", DisplayNameEscaping.None, "1,\"two\",3.5")]
    [InlineData("Customers(value: Customer { Id = 7, Name = \"Ann\" })", DisplayNameEscaping.None, "Customer{Id=7,Name=\"Ann\"}")]
    [InlineData("Strings(value: \"3,5\")", DisplayNameEscaping.None, "\"3,5\"")]
    [InlineData("Strings(value: \\\"say \\\\\\\"hi\\\\\\\"\\\")", DisplayNameEscaping.Backslash, "\"say \\\"hi\\\"\"")]
    [InlineData("Dates (1/15/2024 10:30:00 AM)", DisplayNameEscaping.None, "1/15/2024 10:30:00 AM")]
    [InlineData("Overloaded(???: 1)", DisplayNameEscaping.None, "1")]
    [InlineData("Chars(value: 'a')", DisplayNameEscaping.None, "'a'")]
    [InlineData("Quote(value: '\\'')", DisplayNameEscaping.None, "'\\''")]
    public void ADisplayNameGivesItsCanonicalCaseId(string displayName, DisplayNameEscaping escaping, string caseId) =>
        Assert.Equal(new CaseIdResult(caseId, null), CaseIds.FromDisplayName(displayName, escaping));

    [Theory]
    [InlineData("CheckoutWorks")]
    [InlineData("Checkout works")]
    [InlineData("Acme.Shop.Tests.PlainTests.Adds()")]
    [InlineData("Row display name")]
    [InlineData("Customer's cart")]
    [InlineData("Checkout (happy path")]
    [InlineData("")]
    [InlineData(null)]
    public void ANameWithoutAnArgumentListHasNoCaseId(string? displayName) =>
        Assert.Equal(CaseIdResult.None, CaseIds.FromDisplayName(displayName));

    [Fact]
    public void TextBeforeTheArgumentListIsIgnored()
    {
        Assert.Equal("1,\"a\"", CaseIds.FromDisplayName("Priced item(qty: 1, sku: \"a\")").CaseId);
        Assert.Equal("1,\"a\"", CaseIds.FromDisplayName("Customer's (cart)(qty: 1, sku: \"a\")").CaseId);
        Assert.Equal("1", CaseIds.FromDisplayName("GenericMethod<Int32>(value: 1)").CaseId);
    }

    [Fact]
    public void ACommaInsideAStringIsNotADecimalComma()
    {
        Assert.Equal("\"3,5\"", CaseIds.FromDisplayName("Strings(value: \"3,5\")").CaseId);
        Assert.Equal("\"3.5\"", CaseIds.FromDisplayName("Strings(value: \"3.5\")").CaseId);
        Assert.Equal("1,\"3,5\",3.5", CaseIds.FromDisplayName("Multi(a: 1, b: \"3,5\", c: 3,5)").CaseId);
        Assert.Equal("'5',[1.5,2.5]", CaseIds.FromDisplayName("Mixed(c: '5', values: [1,5, 2,5])").CaseId);
    }

    [Theory]
    [InlineData("Strings(value: \"pppppppppp\"···)", "\"pppppppppp\"···")]
    [InlineData("Arrays(value: [1, 2, 3, 4, 5, ···])", "[1,2,3,4,5,···]")]
    [InlineData("Arrays([1, 2, 3, 4, 5, ...])", "[1,2,3,4,5,...]")]
    [InlineData("Strings(value: \"pppp\"…)", "\"pppp\"…")]
    [InlineData("Nested(value: Box { Items = [1, 2, ...] })", "Box{Items=[1,2,...]}")]
    public void TruncatedNamesAreUnsafe(string displayName, string caseId) =>
        Assert.Equal(new CaseIdResult(caseId, CaseIdUnsafeReason.Truncated), CaseIds.FromDisplayName(displayName));

    [Fact]
    public void AnEllipsisInsideAStringIsNotTruncation() =>
        Assert.Equal(new CaseIdResult("\"wait...\"", null), CaseIds.FromDisplayName("Strings(\"wait...\")"));

    [Theory]
    [InlineData("Customers (Acme.Shop.Tests.Customer)", "Acme.Shop.Tests.Customer")]
    [InlineData("Customers([Acme.Shop.Tests.Customer])", "[Acme.Shop.Tests.Customer]")]
    [InlineData("Boxes(value: Acme.Shop.Box`1)", "Acme.Shop.Box`1")]
    [InlineData("Items(1, Acme.Shop.Item[])", "1,Acme.Shop.Item[]")]
    [InlineData("Nested(Acme.Shop.Outer+Inner)", "Acme.Shop.Outer+Inner")]
    [InlineData("Lists(System.Collections.Generic.List`1[System.Int32])", "System.Collections.Generic.List`1[System.Int32]")]
    [InlineData("Maps(System.Collections.Generic.Dictionary`2[System.String,System.Int32])", "System.Collections.Generic.Dictionary`2[System.String,System.Int32]")]
    [InlineData("Maps(System.Collections.Generic.Dictionary`2[System.String,System.Collections.Generic.List`1[System.Int32]])", "System.Collections.Generic.Dictionary`2[System.String,System.Collections.Generic.List`1[System.Int32]]")]
    [InlineData("Boxes(Acme.Shop.Box`1[Customer])", "Acme.Shop.Box`1[Customer]")]
    [InlineData("Boxes(Box`1[System.Int32])", "Box`1[System.Int32]")]
    [InlineData("Jagged(Acme.Shop.Item[][])", "Acme.Shop.Item[][]")]
    [InlineData("Grid(System.Int32[,])", "System.Int32[,]")]
    [InlineData("Lists(System.Collections.Generic.List`1[System.Int32][])", "System.Collections.Generic.List`1[System.Int32][]")]
    [InlineData("Nested(Acme.Shop.Box`1+Item[System.Int32])", "Acme.Shop.Box`1+Item[System.Int32]")]
    [InlineData("Named(value: System.Collections.Generic.List`1[System.Int32])", "System.Collections.Generic.List`1[System.Int32]")]
    public void TypeNameOnlyArgumentsAreUnsafe(string displayName, string caseId) =>
        Assert.Equal(new CaseIdResult(caseId, CaseIdUnsafeReason.TypeNameOnly), CaseIds.FromDisplayName(displayName));

    [Theory]
    [InlineData("Doubles(double.NaN)")]
    [InlineData("Floats(float.PositiveInfinity)")]
    [InlineData("Enums(Red)")]
    [InlineData("Bools(True)")]
    [InlineData("Strings(\"Acme.Shop.Tests.Customer\")")]
    [InlineData("Doubles(1.5)")]
    [InlineData("Items(Acme.Shop.Items[0])")]
    public void ValuesThatLookDottedAreNotTypeNames(string displayName) =>
        Assert.Null(CaseIds.FromDisplayName(displayName).Unsafe);

    [Theory]
    [InlineData("Strings(1, \"a)")]
    [InlineData("Arrays(1, [2)")]
    [InlineData("Smile :)")]
    [InlineData("Arrays(1, 2])")]
    [InlineData("Mixed(value: {1, 2)")]
    public void UnbalancedArgumentListsAreUnsafe(string displayName) =>
        Assert.Equal(new CaseIdResult(null, CaseIdUnsafeReason.Unparsable), CaseIds.FromDisplayName(displayName));

    [Fact]
    public void AProducerCaseIdWins()
    {
        object?[] arguments = [10.5m, "EUR"];

        TestIdentity argumentsLast = new TestIdentityBuilder()
            .WithFullyQualifiedName("Shop.Tests.CartTests.AddsItem")
            .WithDisplayNameCase("AddsItem(price: 10,5, currency: \"EUR\")")
            .WithCaseArguments(arguments)
            .Build();
        TestIdentity argumentsFirst = new TestIdentityBuilder()
            .WithFullyQualifiedName("Shop.Tests.CartTests.AddsItem")
            .WithCaseArguments(arguments)
            .WithDisplayNameCase("AddsItem(price: 99, currency: \"USD\")")
            .Build();

        Assert.Equal("10.5,\"EUR\"", argumentsLast.CaseId);
        Assert.Equal(CaseIdSource.Producer, argumentsLast.CaseIdSource);
        Assert.Equal("fqn:Shop.Tests.CartTests.AddsItem#10.5,\"EUR\"", argumentsLast.Key);
        Assert.Equal(argumentsLast, argumentsFirst);

        TestIdentity displayNameOnly = new TestIdentityBuilder()
            .WithFullyQualifiedName("Shop.Tests.CartTests.AddsItem")
            .WithDisplayNameCase("AddsItem(price: 10,5, currency: \"EUR\")")
            .Build();
        Assert.Equal("10.5,\"EUR\"", displayNameOnly.CaseId);
        Assert.Equal(CaseIdSource.DisplayName, displayNameOnly.CaseIdSource);
    }

    [Fact]
    public void ProducerCaseIdsAreInvariant()
    {
        object?[] arguments =
        [
            null, true, false, 42, -7L, (byte)255, 10.50m, 0.1, 0.1f, 1e20, -0.0, double.NaN, double.PositiveInfinity,
            "say \"hi\"\n\t\\", 'a', '\'', new DateTime(2024, 1, 15, 10, 30, 0, DateTimeKind.Utc),
            new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.FromHours(1)),
            new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301"), DayOfWeek.Monday, new[] { 1.5, 2.5 }, new List<string> { "a", "b" },
            new Money(10.5m), TimeSpan.FromMinutes(90), "\u0001",
        ];

        const string Expected =
            "null,true,false,42,-7,255,10.50,0.10000000000000001,0.100000001,1E+20,-0,NaN,Infinity,"
            + "\"say \\\"hi\\\"\\n\\t\\\\\",'a','\\'',2024-01-15T10:30:00.0000000Z,"
            + "2024-01-15T10:30:00.0000000+01:00,"
            + "3f2504e0-4f89-11d3-9a0c-0305e82c3301,Monday,[1.5,2.5],[\"a\",\"b\"],"
            + "EUR 10.5,01:30:00,\"\\u0001\"";

        CultureInfo culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(new CaseIdResult(Expected, null), CaseIds.FromArguments(arguments));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void AnArgumentThatPrintsOnlyItsTypeNameIsUnsafe()
    {
        Assert.Equal(
            new CaseIdResult("1,Xping.Session.Tests.Identity.CaseIdsTests+Opaque", CaseIdUnsafeReason.TypeNameOnly),
            CaseIds.FromArguments([1, new Opaque()]));
        Assert.Equal(CaseIdUnsafeReason.TypeNameOnly, CaseIds.FromArguments([new[] { new Opaque() }]).Unsafe);
        Assert.Equal(CaseIdUnsafeReason.TypeNameOnly, CaseIds.FromArguments([new OpaqueStruct()]).Unsafe);
        Assert.Null(CaseIds.FromArguments([new Money(1m)]).Unsafe);
    }

    [Fact]
    public void NoArgumentsIsNoCase()
    {
        Assert.Equal(CaseIdResult.None, CaseIds.FromArguments([]));
        Assert.Equal(CaseIdResult.None, CaseIds.FromArguments(null));
    }

    private sealed class Opaque;

    private struct OpaqueStruct;

    // Formats with the provider it is given, so it shows the invariant culture is passed.
    private sealed record Money(decimal Amount) : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider) =>
            "EUR " + Amount.ToString(formatProvider);

        public override string ToString() => ToString(null, CultureInfo.CurrentCulture);
    }
}
