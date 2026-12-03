// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;

namespace Xping.Session.Tests.Identity;

public sealed class FingerprintLookupTests
{
    [Fact]
    public void AnAmbiguousRunNameGetsNoFingerprint()
    {
        FingerprintEntry api = new("one", "Shop.Tests.CartTests.Adds", false);
        FingerprintLookup lookup = FingerprintLookup.From(
        [
            // Two test projects with the same FQN.
            ("Shop.Tests.CartTests.Adds", api),
            ("Shop.Tests.CartTests.Adds", new FingerprintEntry("two", "Shop.Tests.CartTests.Adds", false)),

            // NUnit overloads: one with parameters, one without. The parameter rule must not pick one.
            ("Shop.Tests.CartTests.Overloaded", new FingerprintEntry("three", "Shop.Tests.CartTests.Overloaded", false)),
            ("Shop.Tests.CartTests.Overloaded", new FingerprintEntry("four", "Shop.Tests.CartTests.Overloaded", true)),

            // The same pair twice (a file scanned twice) is not ambiguous.
            ("Shop.Tests.CartTests.Removes", new FingerprintEntry("five", "Shop.Tests.CartTests.Removes", false)),
            ("Shop.Tests.CartTests.Removes", new FingerprintEntry("five", "Shop.Tests.CartTests.Removes", false)),
        ]);

        Assert.Null(lookup.Find("Shop.Tests.CartTests.Adds", hasCaseId: false));
        Assert.Null(lookup.Find("Shop.Tests.CartTests.Overloaded", hasCaseId: false));
        Assert.Null(lookup.Find("Shop.Tests.CartTests.Overloaded", hasCaseId: true));
        Assert.Equal("five", lookup.Find("Shop.Tests.CartTests.Removes", hasCaseId: false)?.Fingerprint);
        Assert.Null(lookup.Find("Shop.Tests.CartTests.Unknown", hasCaseId: false));
        Assert.Null(FingerprintLookup.Empty.Find("Shop.Tests.CartTests.Removes", hasCaseId: false));
    }

    [Fact]
    public void AnEntryWithoutAFingerprintStillMakesARunNameAmbiguous()
    {
        // Two test projects with the same FQN, only one fingerprinted (Spec 012 §9.4).
        FingerprintLookup lookup = FingerprintLookup.From(
        [
            ("Shop.Tests.CartTests.Adds", new FingerprintEntry("pin", "Shop.Tests.CartTests.Adds", false)),
            ("Shop.Tests.CartTests.Adds", new FingerprintEntry(null, "Shop.Tests.CartTests.Adds", false)),
        ]);

        Assert.Null(lookup.Find("Shop.Tests.CartTests.Adds", hasCaseId: false));
    }

    [Fact]
    public void AnEntryWithoutAFingerprintGivesTheDeclaringName()
    {
        FingerprintEntry inherited = new(null, "Shop.Tests.CartBase.Adds", false);
        FingerprintLookup lookup = FingerprintLookup.From([("Shop.Tests.ApiCart.Adds", inherited)]);

        FingerprintEntry? found = lookup.Find("Shop.Tests.ApiCart.Adds", hasCaseId: false);

        Assert.Same(inherited, found);
        Assert.Null(found!.Fingerprint);
        Assert.Equal("Shop.Tests.CartBase.Adds", found.DeclaringFullyQualifiedName);
    }

    [Fact]
    public void ADisplayNameCaseNeverJoinsAMethodWithoutParameters()
    {
        // [Fact(DisplayName = "Checkout (happy path)")] reads as method Checkout, case "happy path".
        FingerprintLookup lookup = FingerprintLookup.From(
            [("Shop.Tests.CartTests.Checkout", new FingerprintEntry("pin", "Shop.Tests.CartTests.Checkout", false))]);

        Assert.Null(lookup.Find("Shop.Tests.CartTests.Checkout", hasCaseId: true));
        Assert.Equal("pin", lookup.Find("Shop.Tests.CartTests.Checkout", hasCaseId: false)?.Fingerprint);
    }

    [Fact]
    public void ACaseWithoutAnIdNeverJoinsAParameterizedMethod()
    {
        FingerprintLookup lookup = FingerprintLookup.From(
            [("Shop.Tests.CartTests.Prices", new FingerprintEntry("pin", "Shop.Tests.CartTests.Prices", true))]);

        Assert.Null(lookup.Find("Shop.Tests.CartTests.Prices", hasCaseId: false));
        Assert.Equal("pin", lookup.Find("Shop.Tests.CartTests.Prices", hasCaseId: true)?.Fingerprint);
    }

    [Fact]
    public void TheLookupMatchesClosedGenericRunNamesToTheirOpenForm()
    {
        FingerprintEntry entry = new("pin", "Acme.Shop.Tests.GenericFixture`1.GenericFixtureTest", false);
        FingerprintEntry nested = new("nested", "Acme.Shop.Tests.Outer`2+Inner.Test", false);
        FingerprintLookup lookup = FingerprintLookup.From(
        [
            ("Acme.Shop.Tests.GenericFixture`1.GenericFixtureTest", entry),

            // A pair given in closed form is opened too.
            ("Acme.Shop.Tests.Outer<Int32, List<String>>+Inner.Test", nested),
        ]);

        Assert.Same(entry, lookup.Find("Acme.Shop.Tests.GenericFixture<Int32>.GenericFixtureTest", hasCaseId: false));
        Assert.Same(entry, lookup.Find("Acme.Shop.Tests.GenericFixture<String>.GenericFixtureTest", hasCaseId: false));
        Assert.Same(nested, lookup.Find("Acme.Shop.Tests.Outer<String, Dictionary<String, Int32>>+Inner.Test", hasCaseId: false));
        Assert.Null(lookup.Find("Acme.Shop.Tests.GenericFixture<Int32, Int32>.GenericFixtureTest", hasCaseId: false));
    }
}
