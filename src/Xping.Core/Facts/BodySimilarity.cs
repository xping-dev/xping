// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>How alike two test bodies are (Spec 003 §6.1). Spec 017 owns the thresholds.</summary>
public static class BodySimilarity
{
    private const int ShingleLength = 4;

    /// <summary>
    /// The Dice score of the sets of 4-token shingles, from 0 to 1. A body of 1–3 tokens is one
    /// shingle; an empty body scores 0 against anything.
    /// </summary>
    /// <param name="a">One body's tokens.</param>
    /// <param name="b">The other body's tokens.</param>
    /// <returns>The score.</returns>
    public static double Score(IReadOnlyList<string> a, IReadOnlyList<string> b) => ExactScore(a, b).Value;

    /// <summary>
    /// How much of <paramref name="a"/> is in <paramref name="b"/>: <c>|A∩B| / |A|</c> over the same
    /// shingle sets as <see cref="Score"/>. 0 when <paramref name="a"/> has no tokens. Not symmetric.
    /// </summary>
    /// <param name="a">The body measured.</param>
    /// <param name="b">The body it may be in.</param>
    /// <returns>The containment, from 0 to 1.</returns>
    public static double Containment(IReadOnlyList<string> a, IReadOnlyList<string> b) => ExactContainment(a, b).Value;

    /// <summary>
    /// How much of <paramref name="a"/> the bodies <paramref name="b"/> hold together:
    /// <c>|A ∩ ⋃Bᵢ| / |A|</c>. 0 when <paramref name="a"/> has no tokens.
    /// </summary>
    /// <param name="a">The body measured.</param>
    /// <param name="b">The bodies that may hold it.</param>
    /// <returns>The coverage, from 0 to 1.</returns>
    public static double Coverage(IReadOnlyList<string> a, IReadOnlyList<IReadOnlyList<string>> b) => ExactCoverage(a, b).Value;

    /// <summary>The exact form of <see cref="Score"/>, for threshold checks (Spec 017 §2).</summary>
    internal static Fraction ExactScore(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        HashSet<string> left = Shingles(a);
        HashSet<string> right = Shingles(b);
        return Dice(left.Count(right.Contains), left.Count, right.Count);
    }

    /// <summary>The exact form of <see cref="Containment"/>.</summary>
    internal static Fraction ExactContainment(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        HashSet<string> left = Shingles(a);
        HashSet<string> right = Shingles(b);
        return Part(left.Count(right.Contains), left.Count);
    }

    /// <summary>The exact form of <see cref="Coverage"/>.</summary>
    internal static Fraction ExactCoverage(IReadOnlyList<string> a, IReadOnlyList<IReadOnlyList<string>> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        HashSet<string> left = Shingles(a);
        HashSet<string> union = new(StringComparer.Ordinal);
        foreach (IReadOnlyList<string> tokens in b)
            union.UnionWith(Shingles(tokens));
        return Part(left.Count(union.Contains), left.Count);
    }

    /// <summary><c>2·shared / (a + b)</c>; 0 when either set is empty.</summary>
    internal static Fraction Dice(int shared, int a, int b) =>
        a == 0 || b == 0 ? Fraction.Zero : new Fraction(2L * shared, (long)a + b);

    /// <summary><c>shared / whole</c>; 0 when the set is empty.</summary>
    internal static Fraction Part(int shared, int whole) =>
        whole == 0 ? Fraction.Zero : new Fraction(shared, whole);

    /// <summary>
    /// The shingle set of a body (§6.1): runs of four tokens, as their delimited text; a body of
    /// 1–3 tokens is one shingle; no tokens, no shingles.
    /// </summary>
    internal static HashSet<string> Shingles(IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        HashSet<string> shingles = new(StringComparer.Ordinal);
        if (tokens.Count == 0)
            return shingles;

        if (tokens.Count < ShingleLength)
        {
            shingles.Add(BodyHash.Delimited(tokens));
            return shingles;
        }

        string[] window = new string[ShingleLength];
        for (int start = 0; start + ShingleLength <= tokens.Count; start++)
        {
            for (int i = 0; i < ShingleLength; i++)
                window[i] = tokens[start + i];
            shingles.Add(BodyHash.Delimited(window));
        }

        return shingles;
    }
}
