// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.Core.Results;

/// <summary>
/// The order of diagnostics in a check result (Spec 007 §8): code, then file (absent first),
/// line, column and message, all ordinal, so config errors stay in line order.
/// </summary>
public static class DiagnosticOrder
{
    /// <summary><see cref="Compare"/> as a comparer.</summary>
    public static IComparer<Diagnostic> Comparer { get; } = Comparer<Diagnostic>.Create(Compare);

    /// <summary>Compares two diagnostics.</summary>
    /// <param name="left">A diagnostic.</param>
    /// <param name="right">Another diagnostic.</param>
    /// <returns>Negative when <paramref name="left"/> comes first.</returns>
    public static int Compare(Diagnostic? left, Diagnostic? right)
    {
        if (ReferenceEquals(left, right))
            return 0;
        if (left is null)
            return -1;
        if (right is null)
            return 1;

        // string.CompareOrdinal puts null first; int? compares null first as well.
        int order = string.CompareOrdinal(left.Code, right.Code);
        if (order == 0)
            order = string.CompareOrdinal(left.File, right.File);
        if (order == 0)
            order = Nullable.Compare(left.Line, right.Line);
        if (order == 0)
            order = Nullable.Compare(left.Column, right.Column);
        if (order == 0)
            order = string.CompareOrdinal(left.Message, right.Message);
        return order;
    }
}
