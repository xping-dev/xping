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

    [Fact]
    public void ContainmentIsNotSymmetric()
    {
        // a b c d e → {abcd, bcde}; a b c d → {abcd}.
        string[] whole = ["a", "b", "c", "d", "e"];
        string[] half = ["a", "b", "c", "d"];

        Assert.Equal(1.0, BodySimilarity.Containment(half, whole));
        Assert.Equal(0.5, BodySimilarity.Containment(whole, half));
    }

    [Fact]
    public void CoverageUnitesTheSet()
    {
        // a b c d e f → {abcd, bcde, cdef}: the first piece holds one, the second another.
        string[] whole = ["a", "b", "c", "d", "e", "f"];
        string[] first = ["a", "b", "c", "d"];
        string[] second = ["c", "d", "e", "f"];

        Assert.Equal(1.0 / 3, BodySimilarity.Coverage(whole, [first]), 12);
        Assert.Equal(2.0 / 3, BodySimilarity.Coverage(whole, [first, second]), 12);
        Assert.Equal(0.0, BodySimilarity.Coverage(whole, []));
    }

    [Fact]
    public void AnEmptyBodyContainsNothing()
    {
        Assert.Equal(0.0, BodySimilarity.Containment([], ["a"]));
        Assert.Equal(0.0, BodySimilarity.Containment(["a"], []));
        Assert.Equal(0.0, BodySimilarity.Coverage([], [["a"]]));
    }

    [Fact]
    public void TheExactFormsAreFractions()
    {
        string[] whole = ["a", "b", "c", "d", "e"];
        string[] half = ["a", "b", "c", "d"];

        Assert.Equal(new Fraction(2, 3), BodySimilarity.ExactScore(whole, half));
        Assert.Equal(new Fraction(1, 2), BodySimilarity.ExactContainment(whole, half));
        Assert.Equal(new Fraction(1, 2), BodySimilarity.ExactCoverage(whole, [half]));

        // 9/10 leads 8/10 by exactly 1/10, though 0.9 − 0.8 is under 0.1 as doubles.
        Assert.True(new Fraction(9, 10).LeadsBy(new Fraction(8, 10), new Fraction(1, 10)));
        Assert.False(new Fraction(9, 10).LeadsBy(new Fraction(81, 100), new Fraction(1, 10)));
    }

    private static string Sha256Prefix(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
}
