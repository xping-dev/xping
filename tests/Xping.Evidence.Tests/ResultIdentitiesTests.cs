// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests;

public sealed class ResultIdentitiesTests
{
    [Fact]
    public void AnUnfingerprintedInheritedTestGetsItsDeclaringName()
    {
        // The identity scan gives every test an entry, with or without a fingerprint (Spec 012 §9.4).
        FingerprintLookup lookup = FingerprintLookup.From(
            [("Shop.Tests.ApiCart.Adds", new FingerprintEntry(null, "Shop.Tests.CartBase.Adds", false))]);

        TestIdentity identity = ResultIdentities
            .Builder(TestNames.FromResult("Shop.Tests.ApiCart", "Adds"), "Adds", DisplayNameEscaping.None, lookup)
            .Build();

        Assert.Equal("Shop.Tests.CartBase.Adds", identity.FullyQualifiedName);
        Assert.Equal("Shop.Tests.ApiCart", identity.ConcreteClass);
        Assert.Null(identity.Fingerprint);
        Assert.Equal(IdentityKeyKind.Fqn, identity.KeyKind);
    }

    [Fact]
    public void AFingerprintedInheritedTestIsKeyedByItsFingerprint()
    {
        FingerprintLookup lookup = FingerprintLookup.From(
            [("Shop.Tests.ApiCart.Adds", new FingerprintEntry("pin", "Shop.Tests.CartBase.Adds", false))]);

        TestIdentity identity = ResultIdentities
            .Builder(TestNames.FromResult("Shop.Tests.ApiCart", "Adds"), "Adds", DisplayNameEscaping.None, lookup)
            .Build();

        Assert.Equal("Shop.Tests.CartBase.Adds", identity.FullyQualifiedName);
        Assert.Equal("Shop.Tests.ApiCart", identity.ConcreteClass);
        Assert.Equal("pin", identity.Fingerprint);
        Assert.Equal(IdentityKeyKind.Fingerprint, identity.KeyKind);
    }
}
