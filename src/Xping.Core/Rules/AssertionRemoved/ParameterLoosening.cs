// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.AssertionRemoved;

/// <summary>A parameter on a root that got looser (Spec 028 §8).</summary>
/// <param name="Root">The root.</param>
/// <param name="Role">The parameter's role.</param>
/// <param name="OldIndex">The kept old assertion holding it.</param>
/// <param name="NewIndex">The new assertion holding it.</param>
/// <param name="OldValue">The old value.</param>
/// <param name="NewValue">The new value.</param>
/// <param name="Ratio">How many times looser; null for bounds and a zero denominator.</param>
internal sealed record LoosenedParameter(
    string Root,
    ParameterRole Role,
    int OldIndex,
    int NewIndex,
    double OldValue,
    double NewValue,
    double? Ratio);

/// <summary>Finds loosened parameters (Spec 028 §8).</summary>
internal static class ParameterLoosening
{
    private const string ElapsedAssertion = "elapsedAssertion";

    /// <summary>
    /// Compares, per root and role, the one kept old assertion with the role and the one live
    /// recognized new assertion with it, at the same level. An elapsed-time upper bound both sides'
    /// timeouts cover is XP002's.
    /// </summary>
    /// <param name="old">The old side.</param>
    /// <param name="new">The new side.</param>
    /// <param name="kept">The indices of the kept old assertions, in order.</param>
    /// <param name="looserRatio">The ratio from which a tolerance, precision or count fires.</param>
    /// <returns>The loosened parameters, by root in order of first occurrence, then by role.</returns>
    public static IReadOnlyList<LoosenedParameter> Find(AssertionSide old, AssertionSide @new, IReadOnlyList<int> kept, double looserRatio)
    {
        int[] recognized = [.. LevelComparison.RecognizedLive(@new)];
        List<LoosenedParameter> loosened = [];
        foreach (string root in kept.Select(i => old.Assertions[i].Subject!.Root).Distinct(StringComparer.Ordinal))
        {
            foreach (ParameterRole role in Enum.GetValues<ParameterRole>())
            {
                int[] olds = [.. kept.Where(i => LevelComparison.OnRoot(old.Assertions[i], root) && Has(old.Assertions[i], role))];
                int[] news = [.. recognized.Where(j => LevelComparison.OnRoot(@new.Assertions[j], root) && Has(@new.Assertions[j], role))];
                if (olds is not [int oldIndex] || news is not [int newIndex])
                    continue;

                AssertionFact before = old.Assertions[oldIndex];
                AssertionFact after = @new.Assertions[newIndex];
                if (before.Level != after.Level)
                    continue;
                if (role == ParameterRole.UpperBound
                    && IsElapsed(before, old.Owners[oldIndex], root)
                    && IsElapsed(after, @new.Owners[newIndex], root))
                {
                    continue;
                }

                double oldValue = Value(before, role);
                double newValue = Value(after, role);
                ParameterComparison comparison = NumericParameters.Compare(role, oldValue, newValue);
                if (comparison.Direction == ParameterDirection.Looser && Fires(role, comparison.Ratio, looserRatio))
                    loosened.Add(new LoosenedParameter(root, role, oldIndex, newIndex, oldValue, newValue, comparison.Ratio));
            }
        }

        return loosened;
    }

    private static bool Fires(ParameterRole role, double? ratio, double looserRatio) => role switch
    {
        // An absent ratio here means a zero denominator: from exact to any tolerance or count.
        ParameterRole.Tolerance or ParameterRole.Precision or ParameterRole.MinCount or ParameterRole.MaxCount =>
            ratio is not { } r || r >= looserRatio,
        ParameterRole.LowerBound or ParameterRole.UpperBound => true,
        _ => false,
    };

    // The bound is the elapsed-time limit a timeout fact of the same version reads, with a value
    // XP002 can compare (Spec 014 §8.4).
    private static bool IsElapsed(AssertionFact assertion, TestVersion version, string root) =>
        version.Test.Timeouts.Any(t =>
            string.Equals(t.Source, ElapsedAssertion, StringComparison.Ordinal)
            && t.Span == assertion.Span
            && string.Equals(t.Subject, root, StringComparison.Ordinal)
            && t.Value.Kind is TimeoutValueKind.Declared or TimeoutValueKind.Infinite);

    private static bool Has(AssertionFact assertion, ParameterRole role) =>
        assertion.Parameters.Any(p => p.Role == role);

    private static double Value(AssertionFact assertion, ParameterRole role) =>
        assertion.Parameters.First(p => p.Role == role).Value;
}
