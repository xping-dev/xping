// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using static Xping.Analyzers.CSharp.Tests.Assertions.AssertionHarness;

namespace Xping.Analyzers.CSharp.Tests.Assertions;

/// <summary>Spec 014 §8.5: <c>expected.resolved</c>, the literal an expected value's name holds.</summary>
public sealed class ResolvedExpectationsTests
{
    [Theory]
    [InlineData("var want = 42.50m;", "42.5")]
    [InlineData("const decimal want = 42.50m;", "42.5")]
    [InlineData("var want = -1;", "-1")]
    [InlineData("var want = \"EUR\";", "\"EUR\"")]
    [InlineData("var want = 'a';", "'a'")]
    [InlineData("bool want = true;", "true")]
    [InlineData("string want = null;", "null")]
    [InlineData("decimal want = default;", "default")]
    [InlineData("var want = (42.50m);", "42.5")]
    [InlineData("var first = 42.50m; var want = first;", "42.5")]
    public void AConstantLocalExpectedIsResolved(string declaration, string resolved) =>
        Assert.Equal(
            new ExpectedValue { Fingerprint = "want", Resolved = resolved },
            Expected(declaration + " Assert.Equal(want, cart.Total);"));

    [Theory]
    [InlineData("private const string Currency = \"EUR\";", "Currency")]
    [InlineData("private static readonly string Currency = \"EUR\";", "Currency")]
    [InlineData("private static string Currency => \"EUR\";", "Currency")]
    [InlineData("private const string Currency = \"EUR\";", "CartTests.Currency")]
    public void AConstFieldExpectedIsResolved(string member, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        // Spec 003 §6.3: a fingerprint is the expression's tokens, joined by spaces.
        Assert.Equal(
            new ExpectedValue { Fingerprint = name.Replace(".", " . ", StringComparison.Ordinal), Resolved = "\"EUR\"" },
            Expected($"Assert.Equal({name}, cart.Currency);", member));
    }

    [Theory]
    [InlineData("var want = 42.50m; AssertTotal(cart, want);", "want")]
    [InlineData("AssertTotal(cart, Fee);", "Fee")]
    public void AHelperArgumentIsResolvedInTheCaller(string body, string name)
    {
        // The helper's own local of the same name is another value.
        const string Members = """
            private const decimal Fee = 42.50m;

            private static void AssertTotal(Cart cart, decimal total)
            {
                var other = 1;
                Assert.Equal(total, cart.Total);
            }
            """;

        Assert.Equal(new ExpectedValue { Fingerprint = name, Resolved = "42.5" }, Expected(body, Members));
    }

    [Fact]
    public void AHelpersOwnLocalIsResolvedInTheHelper() =>
        Assert.Equal(
            new ExpectedValue { Fingerprint = "want", Resolved = "40" },
            Expected(
                "var want = 42.50m; AssertTotal(cart);",
                "private static void AssertTotal(Cart cart) { var want = 40m; Assert.Equal(want, cart.Total); }"));

    [Fact]
    public void AParameterTheHelperWritesAgainIsNotResolved() =>
        Assert.Null(Expected(
            "var want = 42.50m; AssertTotal(cart, want);",
            "private static void AssertTotal(Cart cart, decimal total) { total = Round(total); Assert.Equal(total, cart.Total); }")?.Resolved);

    [Fact]
    public void AParameterExpectedIsNotResolved()
    {
        const string Source = """
            using Xunit;

            namespace Acme.Tests;

            public class CartTests
            {
                [Theory]
                [InlineData(42)]
                public void Checks(int want) => Assert.Equal(want, cart.Total);
            }
            """;

        Assert.Equal(new ExpectedValue { Fingerprint = "want" }, Assert.Single(Single(Source).Assertions).Expected);
    }

    [Theory]
    [InlineData("var want = Quotes.Standard();")]
    [InlineData("var want = 40m + 2;")]
    [InlineData("var want = 42m; want = 40m;")]
    [InlineData("var want = Prices.Standard;")]
    public void ANonLiteralInitializerIsNotResolved(string declaration) =>
        Assert.Equal(new ExpectedValue { Fingerprint = "want" }, Expected(declaration + " Assert.Equal(want, cart.Total);"));

    [Fact]
    public void ALiteralHasNoResolved() =>
        Assert.Equal(new ExpectedValue { Fingerprint = "42.5", Literal = true }, Expected("Assert.Equal(42.50m, cart.Total);"));

    private static ExpectedValue? Expected(string body, string members = "") =>
        Assert.Single(Single(XUnit(body, members)).Assertions).Expected;
}
