// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Facts;
using Xping.Core.Findings;

namespace Xping.Core.Rules.AssertionRemoved;

/// <summary>XP001's phrases and messages (Spec 028 §9.3). Sentences without their final period.</summary>
internal static class AssertionRemovedText
{
    /// <summary>All assertions of the test removed, none swallowed.</summary>
    public static string WholeTest(int removed, AssertionFact first) =>
        removed == 1
            ? $"The assertion {FindingText.Quote(first.Text)} removed"
            : $"All {Number(removed)} assertions removed";

    /// <summary>Removed assertions named: every unmatched old one was removed.</summary>
    public static string Removed(int removed, AssertionFact first) =>
        removed == 1
            ? $"Assertion removed: {FindingText.Quote(first.Text)}"
            : $"{Number(removed)} assertions removed: {FindingText.Quote(first.Text)} and {Number(removed - 1)} more";

    /// <summary>Removed while the test was partly rewritten, so which ones went is unclear.</summary>
    public static string Unmatched(int removed) =>
        removed == 1
            ? "1 assertion removed while the test was rewritten"
            : $"{Number(removed)} assertions removed while the test was rewritten";

    /// <summary>An assertion moved into a catch that hides its failure.</summary>
    public static string Swallowed(string root) =>
        $"Assertion on {FindingText.Quote(root)} is now inside a catch that swallows its failure";

    /// <summary>A kept assertion on a root got weaker.</summary>
    public static string LevelDropped(AssertionFact old, AssertionFact @new, string root) =>
        $"{Capitalize(Phrase(old))} → {Phrase(@new)} on {FindingText.Quote(root)}";

    /// <summary>A parameter on a root got looser.</summary>
    public static string ParameterLoosened(ParameterRole role, SubjectAspect aspect, string root, double oldValue, double newValue, double? ratio)
    {
        string on = FindingText.Quote(root);
        string count = aspect == SubjectAspect.Calls ? "call count" : "count";
        return role switch
        {
            ParameterRole.Tolerance when ratio is { } r => $"Tolerance on {on} {Ratio(r)}× looser ({Number(oldValue)} → {Number(newValue)})",
            ParameterRole.Tolerance => $"Tolerance on {on} was exact, now {Number(newValue)}",
            ParameterRole.Precision => $"Precision on {on} cut from {Number(oldValue)} to {Number(newValue)} decimal places",
            ParameterRole.MinCount => $"Minimum {count} on {on} lowered from {Number(oldValue)} to {Number(newValue)}",
            ParameterRole.MaxCount => $"Maximum {count} on {on} raised from {Number(oldValue)} to {Number(newValue)}",
            ParameterRole.LowerBound => $"Lower bound on {on} lowered from {Number(oldValue)} to {Number(newValue)}",
            ParameterRole.UpperBound => $"Upper bound on {on} raised from {Number(oldValue)} to {Number(newValue)}",
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Not a loosened parameter role."),
        };
    }

    /// <summary>
    /// What an assertion checks, by level and aspect (§9.3). Facts don't mark negative checks, so
    /// the shape phrases stay neutral.
    /// </summary>
    public static string Phrase(AssertionFact assertion)
    {
        IReadOnlyList<NumericParameter> parameters = assertion.Parameters;
        bool lowerBoundZeroOnly = parameters is [{ Role: ParameterRole.LowerBound, Value: 0 }];
        return (assertion.Level, AssertionPairs.AspectOf(assertion)) switch
        {
            (AssertionLevel.Exact, SubjectAspect.Value) => "exact value",
            (AssertionLevel.Exact, SubjectAspect.Count) => "exact count",
            (AssertionLevel.Exact, SubjectAspect.Throws) => "exact exception type",
            (AssertionLevel.Exact, SubjectAspect.Calls) => "exact call count",
            (AssertionLevel.Bounded, SubjectAspect.Value) when lowerBoundZeroOnly => "lower bound 0",
            (AssertionLevel.Bounded, SubjectAspect.Value) when parameters.Any(p => p.Role is ParameterRole.LowerBound or ParameterRole.UpperBound) => "range check",
            (AssertionLevel.Bounded, SubjectAspect.Value) when parameters.Any(p => p.Role is ParameterRole.Tolerance or ParameterRole.Precision) => "approximate value",
            (AssertionLevel.Bounded, SubjectAspect.Value) => "partial match",
            (AssertionLevel.Bounded, SubjectAspect.Count) when lowerBoundZeroOnly => "not-empty check",
            (AssertionLevel.Bounded, SubjectAspect.Count) => "count range",
            (AssertionLevel.Bounded, SubjectAspect.Throws) => "partial exception check",
            (AssertionLevel.Bounded, SubjectAspect.Calls) => "call count range",
            (AssertionLevel.Shape, SubjectAspect.Value) => "shape check",
            (AssertionLevel.Shape, SubjectAspect.Count) => "weak count check",
            (AssertionLevel.Shape, SubjectAspect.Throws) when assertion.Expected is not null => "any exception",
            (AssertionLevel.Shape, SubjectAspect.Throws) => "weak exception check",
            (AssertionLevel.Shape, SubjectAspect.Calls) => "at-least-once check",
            _ => "trivial check",
        };
    }

    /// <summary>A number in invariant culture, shortest round-trip form.</summary>
    public static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A whole number in invariant culture.</summary>
    public static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A ratio rounded to three significant digits (<c>500</c>, <c>2.5</c>).</summary>
    public static double RoundRatio(double ratio)
    {
        if (ratio == 0 || !double.IsFinite(ratio))
            return ratio;
        int digits = 3 - (int)Math.Floor(Math.Log10(Math.Abs(ratio))) - 1;
        if (digits >= 0)
            return Math.Round(ratio, Math.Min(digits, 15));
        double scale = Math.Pow(10, -digits);
        return Math.Round(ratio / scale) * scale;
    }

    private static string Ratio(double ratio) => Number(RoundRatio(ratio));

    private static string Capitalize(string phrase) =>
        phrase.Length == 0 ? phrase : char.ToUpperInvariant(phrase[0]) + phrase[1..];
}
