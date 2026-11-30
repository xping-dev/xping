// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>
/// A range of source (Spec 003 §2): 1-based lines and columns, columns in UTF-16 code units, the
/// end exclusive (one past the last character).
/// </summary>
public sealed record Span
{
    /// <summary>The first line.</summary>
    public required int Line { get; init; }

    /// <summary>The first column on <see cref="Line"/>.</summary>
    public required int Column { get; init; }

    /// <summary>The last line.</summary>
    public required int EndLine { get; init; }

    /// <summary>One past the last column on <see cref="EndLine"/>.</summary>
    public required int EndColumn { get; init; }

    /// <summary>Orders by start, then by end (§2).</summary>
    internal static int Compare(Span left, Span right)
    {
        int order = left.Line.CompareTo(right.Line);
        if (order == 0)
            order = left.Column.CompareTo(right.Column);
        if (order == 0)
            order = left.EndLine.CompareTo(right.EndLine);
        if (order == 0)
            order = left.EndColumn.CompareTo(right.EndColumn);
        return order;
    }
}
