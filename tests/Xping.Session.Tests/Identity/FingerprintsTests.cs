// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.Session.Identity;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Identity;

public sealed class FingerprintsTests
{
    [Fact]
    public void AHandWrittenFingerprintNeverKeysLikeAName()
    {
        TestIdentity named = new TestIdentityBuilder().WithFullyQualifiedName("Shop.CartTests.Adds").Build();
        TestIdentity pinned = new TestIdentityBuilder().WithFullyQualifiedName("Shop.Other.Test").WithFingerprint("Shop.CartTests.Adds").Build();

        Assert.NotEqual(named.Key, pinned.Key);
    }

    [Theory]
    [InlineData("login-happy-path-v1")]
    [InlineData("Shop.CartTests.Adds")]
    [InlineData("42")]
    public void NonGuidFingerprintsAreReadAndJoinedLikeGuids(string fingerprint)
    {
        Assert.Equal(fingerprint, FingerprintMarkers.ParseComment("// xping:fp " + fingerprint));
        Assert.Equal(fingerprint, FingerprintMarkers.Resolve([fingerprint], []).Fingerprint);

        TestIdentity before = new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithFingerprint(fingerprint).Build();
        TestIdentity after = new TestIdentityBuilder().WithFullyQualifiedName("C.D").WithFingerprint(fingerprint).Build();

        Assert.Equal(IdentityKeyKind.Fingerprint, before.KeyKind);
        Assert.Equal("fp:" + fingerprint, before.Key);
        Assert.Equal(before.Key, after.Key);
    }

    [Fact]
    public void AFingerprintIsTrimmedButNotCaseFolded()
    {
        Assert.Equal("ABC", Fingerprints.Normalize("  ABC\t"));
        Assert.Equal("ABC", new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithFingerprint(" ABC ").Build().Fingerprint);
        Assert.NotEqual(
            new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithFingerprint("ABC").Build().Key,
            new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithFingerprint("abc").Build().Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void ABlankFingerprintIsMissing(string? fingerprint)
    {
        TestIdentity identity = new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithFingerprint(fingerprint).Build();

        Assert.Null(Fingerprints.Normalize(fingerprint));
        Assert.Null(identity.Fingerprint);
        Assert.Equal(IdentityKeyKind.Fqn, identity.KeyKind);
        Assert.Null(FingerprintMarkers.Resolve([fingerprint], [fingerprint]).Fingerprint);
    }

    [Fact]
    public void NewFingerprintsAreLowercaseHyphenatedGuids()
    {
        IFingerprintGenerator generator = new RandomFingerprintGenerator();
        string[] values = [.. Enumerable.Range(0, 20).Select(_ => generator.NewFingerprint())];

        Assert.All(values, v => Assert.Matches(new Regex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$"), v));
        Assert.Equal(values.Length, values.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("TestFingerprint", true)]
    [InlineData("TestFingerprintAttribute", true)]
    [InlineData("XpingFingerprint", true)]
    [InlineData("XpingFingerprintAttribute", true)]
    [InlineData("global::TestFingerprint", true)]
    [InlineData("global::Xping.Sdk.Core.XpingFingerprintAttribute", true)]
    [InlineData("Xping.Sdk.TestFingerprint", true)]
    [InlineData("Sdk::TestFingerprintAttribute", true)]
    [InlineData("Sdk::Attributes.TestFingerprint", true)]
    [InlineData("MyTestFingerprint", false)]
    [InlineData("TestFingerprints", false)]
    [InlineData("testfingerprint", false)]
    [InlineData("Fingerprint", false)]
    [InlineData("TestFingerprint.Other", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void EveryAttributeSpellingIsMatchedByName(string? name, bool matches) =>
        Assert.Equal(matches, FingerprintAttributes.IsMatch(name));

    [Theory]
    [InlineData("// xping:fp abc", "abc")]
    [InlineData("# xping:fp abc", "abc")]
    [InlineData("-- xping:fp abc", "abc")]
    [InlineData("//xping:fp abc", "abc")]
    [InlineData("   //   xping:fp \t  abc   ", "abc")]
    [InlineData("// xping:fp 3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93", "3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93")]
    [InlineData("// xping:fpx abc", null)]
    [InlineData("// XPING:FP abc", null)]
    [InlineData("/* xping:fp abc */", null)]
    [InlineData("// xping:fp", null)]
    [InlineData("// xping:fp   ", null)]
    [InlineData("xping:fp abc", null)]
    [InlineData("// see xping:fp abc", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ACommentMarkerIsReadInEveryCommentStyle(string? comment, string? expected) =>
        Assert.Equal(expected, FingerprintMarkers.ParseComment(comment));

    [Fact]
    public void TheNativeMarkerWinsOverAComment()
    {
        Assert.Equal(new FingerprintResolution("native", Conflict: true), FingerprintMarkers.Resolve(["native"], ["comment"]));
        Assert.Equal(new FingerprintResolution("native", Conflict: false), FingerprintMarkers.Resolve([" native "], []));
        Assert.Equal(new FingerprintResolution("comment", Conflict: false), FingerprintMarkers.Resolve([], ["comment"]));
    }

    [Fact]
    public void DisagreeingMarkersAreAConflict()
    {
        Assert.Equal(new FingerprintResolution(null, Conflict: true), FingerprintMarkers.Resolve([], ["a", "b"]));
        Assert.Equal(new FingerprintResolution("n", Conflict: true), FingerprintMarkers.Resolve(["n"], ["n", "b"]));
        Assert.Equal(new FingerprintResolution(null, Conflict: true), FingerprintMarkers.Resolve([], ["a", "A"]));
    }

    [Fact]
    public void TwoDisagreeingNativeMarkersAreAConflict()
    {
        Assert.Equal(new FingerprintResolution(null, Conflict: true), FingerprintMarkers.Resolve(["a", "b"], []));
        Assert.Equal(new FingerprintResolution(null, Conflict: true), FingerprintMarkers.Resolve(["a", "b"], ["a"]));
    }

    [Fact]
    public void TheSameValueTwiceIsNotAConflict()
    {
        Assert.Equal(new FingerprintResolution("a", Conflict: false), FingerprintMarkers.Resolve(["a", "a "], ["a", " a"]));
        Assert.Equal(new FingerprintResolution("a", Conflict: false), FingerprintMarkers.Resolve([], ["a", "a "]));
        Assert.Equal(new FingerprintResolution("a", Conflict: false), FingerprintMarkers.Resolve([null, ""], ["a", null, ""]));
    }
}
