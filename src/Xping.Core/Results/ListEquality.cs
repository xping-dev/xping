// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Results;

/// <summary>Element-by-element equality for the lists the result records hold.</summary>
internal static class ListEquality
{
    public static bool Equal<T>(IReadOnlyList<T>? left, IReadOnlyList<T>? right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left is null || right is null)
            return false;
        return left.SequenceEqual(right);
    }

    public static int Hash<T>(IReadOnlyList<T>? items)
    {
        HashCode hash = default;
        if (items is null)
            return 0;
        foreach (T item in items)
            hash.Add(item);
        return hash.ToHashCode();
    }
}
