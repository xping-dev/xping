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
    public static double Score(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (a.Count == 0 || b.Count == 0)
            return 0;

        HashSet<string> left = Shingles(a);
        HashSet<string> right = Shingles(b);
        int shared = left.Count(right.Contains);
        return 2.0 * shared / (left.Count + right.Count);
    }

    private static HashSet<string> Shingles(IReadOnlyList<string> tokens)
    {
        HashSet<string> shingles = new(StringComparer.Ordinal);
        if (tokens.Count < ShingleLength)
        {
            shingles.Add(BodyHash.Delimited(tokens));
            return shingles;
        }

        for (int start = 0; start + ShingleLength <= tokens.Count; start++)
            shingles.Add(BodyHash.Delimited(tokens.Skip(start).Take(ShingleLength)));
        return shingles;
    }
}
