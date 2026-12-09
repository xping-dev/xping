// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Rules.ExpectationChanged;

/// <summary>What changed on a pair (Spec 085 §5.3), in evidence order.</summary>
internal enum ExpectationChangeKind
{
    /// <summary>The expected value.</summary>
    Expected,

    /// <summary>The <c>exactCount</c> parameter.</summary>
    ExactCount,
}

/// <summary>One changed expectation of a same-aspect pair at the same level.</summary>
/// <param name="Kind">What changed.</param>
/// <param name="Pair">The pair.</param>
internal sealed record ExpectationChange(ExpectationChangeKind Kind, AssertionPair Pair);

/// <summary>Finds the expectations that changed between paired assertions (Spec 085 §4, §5).</summary>
internal static class ExpectationComparison
{
    /// <summary>The changed expectations, by the old assertion's position, the expected value first.</summary>
    /// <param name="pairing">The pairing of the group's two sides.</param>
    /// <returns>The changes.</returns>
    public static IReadOnlyList<ExpectationChange> Find(AssertionPairing pairing)
    {
        ArgumentNullException.ThrowIfNull(pairing);

        List<ExpectationChange> changes = [];
        foreach (AssertionPair pair in pairing.Pairs)
        {
            // Passes 1 and 3 pair on the same root and aspect; at another level the edit is XP001's.
            if (pair.Pass is not (1 or 3) || pair.Old.Level is not { } level || pair.New.Level != level)
                continue;

            if (pair.Old.Expected is not null && pair.New.Expected is not null && !AssertionPairs.SameExpected(pair.Old, pair.New))
                changes.Add(new ExpectationChange(ExpectationChangeKind.Expected, pair));

            if (AssertionPairs.ExactCount(pair.Old) is { } before
                && AssertionPairs.ExactCount(pair.New) is { } after
                && NumericParameters.Compare(ParameterRole.ExactCount, before, after).Direction == ParameterDirection.Changed)
            {
                changes.Add(new ExpectationChange(ExpectationChangeKind.ExactCount, pair));
            }
        }

        return changes;
    }
}
