// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

public sealed class BodyTests
{
    [Fact]
    public void IdenticalBodiesHashAlike()
    {
        string hash = BodyHash.Of(["var", "$", "=", "1", ";"]);

        Assert.Equal(hash, BodyHash.Of(["var", "$", "=", "1", ";"]));
        Assert.Matches("^[0-9a-f]{16}$", hash);
        Assert.NotEqual(hash, BodyHash.Of(["var", "$", "=", "2", ";"]));
    }

    [Fact]
    public void TokenBoundariesChangeTheHash() =>
        Assert.NotEqual(BodyHash.Of(["ab", "c"]), BodyHash.Of(["a", "bc"]));

    [Fact]
    public void TheHashIsSha256OfLengthPrefixedTokens() =>
        Assert.Equal(Sha256Prefix("2:ab1:c"), BodyHash.Of(["ab", "c"]));

    [Fact]
    public void IdenticalTokensScoreOne() =>
        Assert.Equal(1.0, BodySimilarity.Score(["a", "b", "c", "d", "e"], ["a", "b", "c", "d", "e"]));

    [Fact]
    public void ShinglesAreRunsOfFour()
    {
        // a b c d e → {abcd, bcde}; a b c d x → {abcd, bcdx}: one of two shared.
        Assert.Equal(0.5, BodySimilarity.Score(["a", "b", "c", "d", "e"], ["a", "b", "c", "d", "x"]));

        // Same tokens, different runs: no shingle shared.
        Assert.Equal(0.0, BodySimilarity.Score(["a", "b", "c", "d"], ["d", "c", "b", "a"]));
    }

    [Fact]
    public void AShortBodyIsOneShingle()
    {
        Assert.Equal(1.0, BodySimilarity.Score(["a", "b"], ["a", "b"]));
        Assert.Equal(0.0, BodySimilarity.Score(["a", "b"], ["a", "b", "c"]));
    }

    [Fact]
    public void AnEmptyBodyScoresZero()
    {
        Assert.Equal(0.0, BodySimilarity.Score([], []));
        Assert.Equal(0.0, BodySimilarity.Score([], ["a"]));
    }

    [Fact]
    public void TheScoreIsSymmetric()
    {
        string[] a = ["a", "b", "c", "d", "e", "f"];
        string[] b = ["a", "b", "c", "d", "x", "e", "f"];

        Assert.Equal(BodySimilarity.Score(a, b), BodySimilarity.Score(b, a));
    }

    [Fact]
    public void RepeatedShinglesCountOnce() =>
        // a a a a a → {aaaa}; a a a a → {aaaa}: the sets are equal.
        Assert.Equal(1.0, BodySimilarity.Score(["a", "a", "a", "a", "a"], ["a", "a", "a", "a"]));

    private static string Sha256Prefix(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
}
