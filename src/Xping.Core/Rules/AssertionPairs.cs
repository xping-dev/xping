// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Rules;

/// <summary>An old and a new assertion matched by <see cref="AssertionPairs.Match"/>.</summary>
/// <param name="OldIndex">The old assertion's index in the old side's list.</param>
/// <param name="NewIndex">The new assertion's index in the new side's list.</param>
/// <param name="Old">The old assertion.</param>
/// <param name="New">The new assertion.</param>
/// <param name="Pass">The pass that matched them, 0–5 (Spec 028 §6.1).</param>
internal sealed record AssertionPair(int OldIndex, int NewIndex, AssertionFact Old, AssertionFact New, int Pass);

/// <summary>The outcome of <see cref="AssertionPairs.Match"/>.</summary>
/// <param name="Pairs">Every pair of every pass, swallows included, in old-side source order.</param>
/// <param name="UnmatchedOld">The indices of the old live assertions left unmatched, in order.</param>
/// <param name="UnmatchedNew">The indices of the new live assertions left unmatched, in order.</param>
internal sealed record AssertionPairing(
    IReadOnlyList<AssertionPair> Pairs,
    IReadOnlyList<int> UnmatchedOld,
    IReadOnlyList<int> UnmatchedNew);

/// <summary>
/// Matches the assertions of the old and new side of a group one to one (Spec 028 §6.1), the pairing
/// XP001 and XP009 share (Spec 085 §4).
/// </summary>
internal static class AssertionPairs
{
    /// <summary>The pass that pairs an old live assertion with a new swallowed one: a swallow.</summary>
    public const int SwallowPass = 2;

    /// <summary>
    /// Runs the six passes, each in source order on both sides, each on what earlier passes left.
    /// Trivial assertions take no part.
    /// </summary>
    /// <param name="old">The old side's assertions, in source order.</param>
    /// <param name="new">The new side's assertions, in source order.</param>
    /// <returns>The pairs and the unmatched live assertions.</returns>
    public static AssertionPairing Match(IReadOnlyList<AssertionFact> old, IReadOnlyList<AssertionFact> @new)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(@new);

        bool[] oldUsed = new bool[old.Count];
        bool[] newUsed = new bool[@new.Count];
        List<AssertionPair> pairs = [];

        void Run(int pass, Func<AssertionFact, bool> oldTakes, Func<AssertionFact, bool> newTakes, Func<AssertionFact, AssertionFact, bool> match)
        {
            for (int i = 0; i < old.Count; i++)
            {
                if (oldUsed[i] || !oldTakes(old[i]))
                    continue;
                for (int j = 0; j < @new.Count; j++)
                {
                    if (newUsed[j] || !newTakes(@new[j]) || !match(old[i], @new[j]))
                        continue;
                    oldUsed[i] = newUsed[j] = true;
                    pairs.Add(new AssertionPair(i, j, old[i], @new[j], pass));
                    break;
                }
            }
        }

        // Rounds of passes 1 and 3: an unchanged assertion pairs with itself before a neighbour on
        // the same root takes it, so the removed one is named. Never changes how many pair.
        Func<AssertionFact, AssertionFact, bool>[] rounds =
        [
            (a, b) => a.Level == b.Level && SameExpectation(a, b) && SameParameters(a, b),
            (a, b) => a.Level == b.Level,
            (_, _) => true,
        ];

        Run(0, IsSwallowed, IsSwallowed, (a, b) => SameRoot(a, b) && SameMatcher(a, b));
        foreach (Func<AssertionFact, AssertionFact, bool> round in rounds)
            Run(1, IsLive, IsLive, (a, b) => SameRoot(a, b) && SameAspect(a, b) && SameMatcher(a, b) && round(a, b));
        Run(SwallowPass, IsLive, IsSwallowed, (a, b) => SameRoot(a, b) && SameMatcher(a, b));
        foreach (Func<AssertionFact, AssertionFact, bool> round in rounds)
            Run(3, IsLive, IsLive, (a, b) => SameRoot(a, b) && SameAspect(a, b) && round(a, b));
        Run(4, IsLive, IsLive, SameRoot);
        Run(5, IsLive, IsLive, (a, b) => a.Subject is null && b.Subject is null && SameMatcher(a, b));

        pairs.Sort((a, b) => a.OldIndex.CompareTo(b.OldIndex));
        return new AssertionPairing(
            pairs,
            [.. Enumerable.Range(0, old.Count).Where(i => !oldUsed[i] && IsLive(old[i]))],
            [.. Enumerable.Range(0, @new.Count).Where(j => !newUsed[j] && IsLive(@new[j]))]);
    }

    /// <summary>
    /// Whether two assertions expect the same thing (Spec 085 §5.1): the same expected value, or one
    /// that can't be compared, and the same exact count.
    /// </summary>
    /// <param name="a">One assertion.</param>
    /// <param name="b">The other.</param>
    /// <returns>True when the expectations are the same or not comparable.</returns>
    public static bool SameExpectation(AssertionFact a, AssertionFact b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        bool expected = a.Expected is null && b.Expected is null
            || a.Expected is not null && b.Expected is not null && SameExpected(a, b);
        return expected && ExactCount(a) == ExactCount(b);
    }

    /// <summary>The expected half of <see cref="SameExpectation"/>.</summary>
    /// <param name="a">One assertion, with an expected value.</param>
    /// <param name="b">The other, with an expected value.</param>
    /// <returns>True when the expected values are the same or not comparable.</returns>
    public static bool SameExpected(AssertionFact a, AssertionFact b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ExpectedValue x = a.Expected ?? throw new ArgumentException("The assertion has no expected value.", nameof(a));
        ExpectedValue y = b.Expected ?? throw new ArgumentException("The assertion has no expected value.", nameof(b));

        if (x.Resolved is not null && y.Resolved is not null)
            return string.Equals(x.Resolved, y.Resolved, StringComparison.Ordinal);
        if (string.Equals(EffectiveValue(x), EffectiveValue(y), StringComparison.Ordinal)
            || string.Equals(x.Fingerprint, y.Fingerprint, StringComparison.Ordinal))
        {
            return true;
        }

        // What a throws assertion expects is a type, so a single name there is the value itself.
        bool types = AspectOf(a) == SubjectAspect.Throws && AspectOf(b) == SubjectAspect.Throws;
        return !types && (IsUnreadName(x) || IsUnreadName(y));
    }

    /// <summary>The literal an expected value's name folds to, else the expression (Spec 085 §5.1).</summary>
    /// <param name="value">The expected value.</param>
    /// <returns>The effective value.</returns>
    public static string EffectiveValue(ExpectedValue value) => value.Resolved ?? value.Fingerprint;

    /// <summary>An assertion's <c>exactCount</c> parameter; null when it has none.</summary>
    /// <param name="assertion">The assertion.</param>
    /// <returns>The count.</returns>
    public static double? ExactCount(AssertionFact assertion) =>
        assertion.Parameters.FirstOrDefault(p => p.Role == ParameterRole.ExactCount)?.Value;

    /// <summary>Whether an assertion sits in a catch that hides its failure.</summary>
    /// <param name="assertion">The assertion.</param>
    /// <returns>True when swallowed.</returns>
    public static bool IsSwallowed(AssertionFact assertion) => assertion.Site?.Swallowed == true;

    /// <summary>Whether an assertion can fail the test: not swallowed and not trivial (Spec 028 §5).</summary>
    /// <param name="assertion">The assertion.</param>
    /// <returns>True when live.</returns>
    public static bool IsLive(AssertionFact assertion) =>
        !IsSwallowed(assertion) && assertion.Level != AssertionLevel.Trivial;

    /// <summary>An assertion's aspect; absent reads as <see cref="SubjectAspect.Value"/>.</summary>
    /// <param name="assertion">The assertion.</param>
    /// <returns>The aspect.</returns>
    public static SubjectAspect AspectOf(AssertionFact assertion) =>
        assertion.Subject?.Aspect ?? SubjectAspect.Value;

    /// <summary>Whether both have a root and the roots are equal (ordinal).</summary>
    /// <param name="a">One assertion.</param>
    /// <param name="b">The other.</param>
    /// <returns>True when the roots are equal.</returns>
    public static bool SameRoot(AssertionFact a, AssertionFact b) =>
        a.Subject is { } x && b.Subject is { } y && string.Equals(x.Root, y.Root, StringComparison.Ordinal);

    /// <summary>Whether both have every parameter role and value in common.</summary>
    /// <param name="a">One assertion.</param>
    /// <param name="b">The other.</param>
    /// <returns>True when the parameters are equal.</returns>
    public static bool SameParameters(AssertionFact a, AssertionFact b) =>
        a.Parameters.Count == b.Parameters.Count
        && Sorted(a.Parameters).SequenceEqual(Sorted(b.Parameters));

    private static IEnumerable<(ParameterRole Role, double Value)> Sorted(IReadOnlyList<NumericParameter> parameters) =>
        parameters.Select(p => (p.Role, p.Value)).OrderBy(p => p.Role).ThenBy(p => p.Value);

    private static bool SameAspect(AssertionFact a, AssertionFact b) => AspectOf(a) == AspectOf(b);

    private static bool SameMatcher(AssertionFact a, AssertionFact b) =>
        string.Equals(a.Matcher, b.Matcher, StringComparison.Ordinal);

    // A single name, not a literal: a local, a parameter or a field whose value isn't known here,
    // so it can't be compared with another expected value (Spec 085 §5.1).
    private static bool IsUnreadName(ExpectedValue value)
    {
        string text = value.Fingerprint;
        if (value.Literal || value.Resolved is not null || text.Length == 0 || !(char.IsLetter(text[0]) || text[0] is '_' or '$' or '@'))
            return false;
        for (int i = 1; i < text.Length; i++)
        {
            if (!(char.IsLetterOrDigit(text[i]) || text[i] is '_' or '$'))
                return false;
        }

        return true;
    }
}
