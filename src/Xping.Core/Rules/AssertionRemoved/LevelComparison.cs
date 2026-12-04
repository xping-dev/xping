// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Rules.AssertionRemoved;

/// <summary>A kept assertion on a root and aspect that got weaker (Spec 028 §7).</summary>
/// <param name="Root">The root.</param>
/// <param name="Aspect">The old side's aspect.</param>
/// <param name="OldIndex">The strongest kept old assertion on the root and aspect.</param>
/// <param name="NewIndex">The strongest new assertion compared with it.</param>
internal sealed record LevelDrop(string Root, SubjectAspect Aspect, int OldIndex, int NewIndex);

/// <summary>Finds level drops (Spec 028 §7).</summary>
internal static class LevelComparison
{
    /// <summary>
    /// Compares, per root and aspect with a kept old assertion, the strongest kept old level with
    /// the strongest new one on that root and aspect, or on the root with any aspect when there is
    /// none. Not compared when the new side has no live recognized assertion on the root.
    /// </summary>
    /// <param name="old">The old side.</param>
    /// <param name="new">The new side.</param>
    /// <param name="kept">The indices of the kept old assertions, in order.</param>
    /// <returns>The drops, in the order their root and aspect first occur.</returns>
    public static IReadOnlyList<LevelDrop> Find(AssertionSide old, AssertionSide @new, IReadOnlyList<int> kept)
    {
        int[] recognized = [.. RecognizedLive(@new)];
        List<LevelDrop> drops = [];
        foreach (IGrouping<(string Root, SubjectAspect Aspect), int> onAspect in kept.GroupBy(i => (old.Assertions[i].Subject!.Root, AssertionPairs.AspectOf(old.Assertions[i]))))
        {
            (string root, SubjectAspect aspect) = onAspect.Key;
            int oldBest = Strongest(old, onAspect);

            int[] candidates = [.. recognized.Where(j => OnRoot(@new.Assertions[j], root) && AssertionPairs.AspectOf(@new.Assertions[j]) == aspect)];
            if (candidates.Length == 0)
                candidates = [.. recognized.Where(j => OnRoot(@new.Assertions[j], root))];
            if (candidates.Length == 0)
                continue;

            int newBest = Strongest(@new, candidates);
            if (@new.Assertions[newBest].Level < old.Assertions[oldBest].Level)
                drops.Add(new LevelDrop(root, aspect, oldBest, newBest));
        }

        return drops;
    }

    /// <summary>The indices of a side's live recognized assertions, in order.</summary>
    public static IEnumerable<int> RecognizedLive(AssertionSide side) =>
        Enumerable.Range(0, side.Assertions.Count)
            .Where(i => AssertionPairs.IsLive(side.Assertions[i]) && side.Assertions[i].Level is not null);

    /// <summary>Whether an assertion's root is the given one.</summary>
    public static bool OnRoot(AssertionFact assertion, string root) =>
        string.Equals(assertion.Subject?.Root, root, StringComparison.Ordinal);

    // The highest level; the first in source order on a tie.
    private static int Strongest(AssertionSide side, IEnumerable<int> indices)
    {
        int best = -1;
        foreach (int i in indices)
        {
            if (best < 0 || side.Assertions[i].Level > side.Assertions[best].Level)
                best = i;
        }

        return best;
    }
}
