// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Findings;

/// <summary>
/// The total order of findings (Spec 004 §5.1): rule, primary path, side, span start, then ID.
/// </summary>
public static class FindingOrder
{
    /// <summary><see cref="Compare"/> as a comparer.</summary>
    public static IComparer<Finding> Comparer { get; } = Comparer<Finding>.Create(Compare);

    /// <summary>Compares two findings.</summary>
    /// <param name="left">A finding.</param>
    /// <param name="right">Another finding.</param>
    /// <returns>Negative when <paramref name="left"/> comes first.</returns>
    public static int Compare(Finding? left, Finding? right)
    {
        if (ReferenceEquals(left, right))
            return 0;
        if (left is null)
            return -1;
        if (right is null)
            return 1;

        int order = string.CompareOrdinal(left.RuleId, right.RuleId);
        if (order == 0)
            order = CompareLocations(left.PrimaryLocation, right.PrimaryLocation);
        if (order == 0)
            order = string.CompareOrdinal(left.Id.Value, right.Id.Value);
        return order;
    }

    private static int CompareLocations(FindingLocation? left, FindingLocation? right)
    {
        // Findings without a location come after the ones with one.
        if (left is null || right is null)
            return (left is null).CompareTo(right is null);

        int order = string.CompareOrdinal(left.Path, right.Path);
        if (order == 0)
            order = SideRank(left.Side).CompareTo(SideRank(right.Side));
        if (order == 0)
            order = CompareStarts(left.Span, right.Span);
        return order;
    }

    // A location without a span comes first in its file.
    private static int CompareStarts(Span? left, Span? right)
    {
        if (left is null || right is null)
            return (left is not null).CompareTo(right is not null);

        int order = left.Line.CompareTo(right.Line);
        return order != 0 ? order : left.Column.CompareTo(right.Column);
    }

    private static int SideRank(LocationSide side) => side == LocationSide.Head ? 0 : 1;
}
