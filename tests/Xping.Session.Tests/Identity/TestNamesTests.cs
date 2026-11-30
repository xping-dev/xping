// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;

namespace Xping.Session.Tests.Identity;

public sealed class TestNamesTests
{
    [Fact]
    public void TheNameBuilderWritesNestedGenericAndFileScopedNames()
    {
        Assert.Equal(
            "Acme.Shop.Tests.Outer+Inner+Deeper.DeeperTest",
            TestNames.Build(["Acme.Shop.Tests"], [new("Outer"), new("Inner"), new("Deeper")], "DeeperTest"));

        // Nested namespace blocks are joined; a file-scoped namespace is one declaration.
        Assert.Equal(
            "Acme.Shop.Tests.PlainTests.Adds",
            TestNames.Build(["Acme", "Shop.Tests"], [new("PlainTests")], "Adds"));
        Assert.Equal(
            "Acme.Shop.Tests.FileScoped.FileScopedTests.Works",
            TestNames.Build(["Acme.Shop.Tests.FileScoped"], [new("FileScopedTests")], "Works"));

        // Open generics take the arity form, at every level.
        Assert.Equal("Acme.Shop.Tests.Base`1.GenericBaseTest", TestNames.Build(["Acme.Shop.Tests"], [new("Base", 1)], "GenericBaseTest"));
        Assert.Equal("N.Outer`2+Inner.T", TestNames.Build(["N"], [new("Outer", 2), new("Inner")], "T"));

        // The global namespace, and verbatim identifiers as metadata names them.
        Assert.Equal("GlobalTests.Works", TestNames.Build([], [new("GlobalTests")], "Works"));
        Assert.Equal("N.class.void", TestNames.Build(["N"], [new("@class")], "@void"));
    }

    [Fact]
    public void ANameNeedsATypeAndAMethod()
    {
        Assert.Throws<ArgumentException>(() => TestNames.Build(["N"], [], "M"));
        Assert.Throws<ArgumentException>(() => TestNames.Build(["N"], [new("T")], " "));
    }

    [Theory]
    [InlineData("Acme.Shop.Tests.ParamTests", "Ints", "Acme.Shop.Tests.ParamTests.Ints")]
    [InlineData("Acme.Shop.Tests.ParamTests", "Acme.Shop.Tests.ParamTests.Ints(value: 1)", "Acme.Shop.Tests.ParamTests.Ints")]
    [InlineData("Acme.Shop.Tests.ParamTests", "GenericMethod<Double>(1.5d)", "Acme.Shop.Tests.ParamTests.GenericMethod")]
    [InlineData("Acme.Shop.Tests.ParamTests", "Multi (1,\"two\",3.5)", "Acme.Shop.Tests.ParamTests.Multi")]
    [InlineData("Acme.Shop.Tests.ParamTests", "Strings(\"x)y\")", "Acme.Shop.Tests.ParamTests.Strings")]
    [InlineData("Acme.Shop.Tests", "GenericFixture<Int32>.GenericFixtureTest", "Acme.Shop.Tests.GenericFixture<Int32>.GenericFixtureTest")]
    [InlineData("Acme.Shop.Tests", "Outer+Inner.InnerTest", "Acme.Shop.Tests.Outer+Inner.InnerTest")]
    [InlineData(" Acme.Shop.Tests.PlainTests ", " Adds ", "Acme.Shop.Tests.PlainTests.Adds")]
    public void AResultNameIsReadBackToTheCanonicalName(string className, string methodName, string runName)
    {
        ResultName name = TestNames.FromResult(className, methodName);

        Assert.Equal(runName, name.RunName);
        Assert.True(name.MethodRecovered);
    }

    [Fact]
    public void ACustomDisplayNameIsNotRecoveredAsAMethod()
    {
        ResultName custom = TestNames.FromResult("Acme.Shop.Tests.DisplayNameTests", "Checkout   works");
        Assert.Equal(new ResultName("Acme.Shop.Tests.DisplayNameTests.Checkout works", MethodRecovered: false), custom);

        // A '.' in a display name is not a class the report cut short.
        Assert.Equal(
            new ResultName("Acme.Shop.Tests.DisplayNameTests.Adds 1.5 items", MethodRecovered: false),
            TestNames.FromResult("Acme.Shop.Tests.DisplayNameTests", "Adds 1.5 items"));

        // A custom name with an argument list keeps only the text before it.
        Assert.Equal(
            new ResultName("Acme.Shop.Tests.DisplayNameTests.Priced item", MethodRecovered: false),
            TestNames.FromResult("Acme.Shop.Tests.DisplayNameTests", "Priced item(qty: 1, sku: \\\"a\\\")", DisplayNameEscaping.Backslash));

        // Read from a display name, "Checkout (happy path)" looks like method Checkout with a case:
        // the lookup's parameter rule (§4.3 step 5) keeps it from another test's fingerprint.
        Assert.Equal(
            new ResultName("Acme.Shop.Tests.DisplayNameTests.Checkout", MethodRecovered: true),
            TestNames.FromResult("Acme.Shop.Tests.DisplayNameTests", "Checkout (happy path)"));
        Assert.Equal("happy path", CaseIds.FromDisplayName("Checkout (happy path)").CaseId);
    }

    [Theory]
    [InlineData("Strings(1, \"a)", "Acme.Shop.Tests.ParamTests.Strings")]
    [InlineData("Multi (1,\"a)", "Acme.Shop.Tests.ParamTests.Multi")]
    [InlineData("Arrays(1, 2])", "Acme.Shop.Tests.ParamTests.Arrays")]
    [InlineData("GenericMethod<Int32>(1, [2)", "Acme.Shop.Tests.ParamTests.GenericMethod")]
    [InlineData("Acme.Shop.Tests.ParamTests.Strings(value: \"a)", "Acme.Shop.Tests.ParamTests.Strings")]
    public void AnUnbalancedArgumentListStillYieldsItsMethod(string methodText, string runName)
    {
        Assert.Equal(new ResultName(runName, MethodRecovered: true), TestNames.FromResult("Acme.Shop.Tests.ParamTests", methodText));
        Assert.Equal(CaseIdUnsafeReason.Unparsable, CaseIds.FromDisplayName(methodText).Unsafe);
    }

    [Fact]
    public void AnUnbalancedCustomNameStaysWhole() =>
        Assert.Equal(
            new ResultName("Acme.Shop.Tests.DisplayNameTests.Smile :)", MethodRecovered: false),
            TestNames.FromResult("Acme.Shop.Tests.DisplayNameTests", "Smile :)"));

    [Theory]
    [InlineData("Acme.Shop.Tests.GenericFixture<Int32>.GenericFixtureTest", "Acme.Shop.Tests.GenericFixture`1.GenericFixtureTest")]
    [InlineData("N.Pair<Int32, String>.T", "N.Pair`2.T")]
    [InlineData("N.Box<Dictionary<String, Int32>>.T", "N.Box`1.T")]
    [InlineData("N.Outer<Int32>+Inner<String, Int32>.T", "N.Outer`1+Inner`2.T")]
    [InlineData("N.Plain.T", "N.Plain.T")]
    public void AClosedGenericRunNameOpensToTheArityForm(string runName, string open) =>
        Assert.Equal(open, TestNames.Open(runName));
}
