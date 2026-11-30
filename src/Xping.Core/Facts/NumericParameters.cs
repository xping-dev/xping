// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>Which way a numeric assertion parameter moved (Spec 003 §6.2).</summary>
public static class NumericParameters
{
    /// <summary>Compares an old and a new value of a parameter with the given role.</summary>
    /// <param name="role">The parameter's role.</param>
    /// <param name="oldValue">The old value.</param>
    /// <param name="newValue">The new value.</param>
    /// <returns>
    /// The direction and, where meaningful, how many times looser the new value is (below 1 when
    /// tighter). No ratio for bounds, exact counts, or a zero denominator.
    /// </returns>
    public static ParameterComparison Compare(ParameterRole role, double oldValue, double newValue)
    {
        // Exact equality on purpose: a parameter is a literal, not a computed value.
        if (oldValue == newValue)
            return new ParameterComparison(ParameterDirection.Same, 1);

        return role switch
        {
            ParameterRole.Tolerance or ParameterRole.MaxCount =>
                new(newValue > oldValue ? ParameterDirection.Looser : ParameterDirection.Tighter, Ratio(newValue, oldValue)),
            ParameterRole.MinCount =>
                new(newValue < oldValue ? ParameterDirection.Looser : ParameterDirection.Tighter, Ratio(oldValue, newValue)),
            ParameterRole.Precision =>
                new(newValue < oldValue ? ParameterDirection.Looser : ParameterDirection.Tighter, Math.Pow(10, oldValue - newValue)),
            ParameterRole.LowerBound =>
                new(newValue < oldValue ? ParameterDirection.Looser : ParameterDirection.Tighter, null),
            ParameterRole.UpperBound =>
                new(newValue > oldValue ? ParameterDirection.Looser : ParameterDirection.Tighter, null),
            ParameterRole.ExactCount => new(ParameterDirection.Changed, null),
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Not a parameter role."),
        };
    }

    private static double? Ratio(double numerator, double denominator) =>
        denominator == 0 ? null : numerator / denominator;
}

/// <summary>The outcome of <see cref="NumericParameters.Compare"/>.</summary>
/// <param name="Direction">Which way the value moved.</param>
/// <param name="Ratio">How many times looser the new value is, when meaningful.</param>
public sealed record ParameterComparison(ParameterDirection Direction, double? Ratio);

/// <summary>Which way a parameter moved.</summary>
public enum ParameterDirection
{
    /// <summary>Unchanged.</summary>
    Same,

    /// <summary>The assertion accepts more.</summary>
    Looser,

    /// <summary>The assertion accepts less.</summary>
    Tighter,

    /// <summary>A different exact expectation, neither looser nor tighter.</summary>
    Changed,
}
