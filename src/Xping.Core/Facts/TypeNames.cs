// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>
/// Q10's type matching (Spec 016 §9.5), shared by every analyzer and Spec 031: exact, with an
/// optional interface prefix, never a substring.
/// </summary>
public static class TypeNames
{
    /// <summary>
    /// Whether two type texts name the same type or one is the other's interface:
    /// <c>a == b</c>, <c>a == "I" + b</c> or <c>b == "I" + a</c>, ordinal, generic arguments included.
    /// </summary>
    /// <param name="a">A type text.</param>
    /// <param name="b">Another type text.</param>
    /// <returns>True when they match.</returns>
    public static bool Matches(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return string.Equals(a, b, StringComparison.Ordinal)
            || string.Equals(a, "I" + b, StringComparison.Ordinal)
            || string.Equals(b, "I" + a, StringComparison.Ordinal);
    }

    /// <summary>The text before the first <c>&lt;</c>: <c>Repository&lt;Order&gt;</c> → <c>Repository</c>.</summary>
    /// <param name="type">A type text.</param>
    /// <returns>The type text without its type arguments.</returns>
    public static string WithoutTypeArguments(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        int open = type.IndexOf('<', StringComparison.Ordinal);
        return open < 0 ? type : type[..open];
    }
}
