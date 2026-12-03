// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.Core.Tests.Diagnostics;

public sealed class SecretScrubberTests
{
    [Fact]
    public void AKnownSecretIsReplacedWhereverItAppears() =>
        Assert.Equal("a <secret> b <secret>", new SecretScrubber(["token-12345678"]).Scrub("a token-12345678 b token-12345678"));

    [Fact]
    public void TheLongerOfTwoOverlappingSecretsGoesFirst()
    {
        var scrubber = new SecretScrubber(["abcdefgh", "abcdefgh-ijklmnop"]);

        Assert.Equal("<secret>", scrubber.Scrub("abcdefgh-ijklmnop"));
        Assert.Equal(["abcdefgh-ijklmnop", "abcdefgh"], scrubber.Secrets);
    }

    [Fact]
    public void AShortValueIsNotASecret() =>
        Assert.Equal("abc is fine", new SecretScrubber(["abc"]).Scrub("abc is fine"));

    [Theory]
    [InlineData("Authorization: Bearer abc123", "Authorization: <secret>")]
    [InlineData("access_token=opaque&x=1", "access_token=<secret>&x=1")]
    [InlineData("""{"accessToken":"a1"}""", """{"accessToken":"<secret>"}""")]
    [InlineData("jwt eyJhbGciOiJFUzI1NiJ9.eyJzdWIiOiIwMSJ9.c2ln end", "jwt <secret> end")]
    public void ThePatternsApplyWithoutKnownSecrets(string text, string expected) =>
        Assert.Equal(expected, SecretScrubber.PatternsOnly.Scrub(text));

    [Fact]
    public void ALongRunIsASecretOnlyInAFailureExcerpt()
    {
        string key = new('A', 44);
        Assert.Equal(key, SecretScrubber.PatternsOnly.Scrub(key));
        Assert.Equal(SecretScrubber.Placeholder, SecretScrubber.FailureExcerpts.Scrub(key));
    }

    [Fact]
    public void NullScrubsToEmpty() => Assert.Equal(string.Empty, SecretScrubber.PatternsOnly.Scrub(null));
}
