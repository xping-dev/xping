// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Core.Policy;

/// <summary>
/// Cleans a suppression reason (Spec 019 §6.6). A reason is untrusted text from the pull request and
/// reaches the JSON and the PR comment, so it becomes one plain line of bounded length.
/// </summary>
public static class SuppressionReasons
{
    /// <summary>The most UTF-16 code units a cleaned reason holds (Spec 007 §4.3).</summary>
    public const int MaxLength = 500;

    private const char Ellipsis = '…';

    /// <summary>
    /// Turns control (Cc) and format (Cf) characters and runs of whitespace into one space, trims,
    /// and cuts the result to 499 code units plus <c>…</c> when it is longer than
    /// <see cref="MaxLength"/>, never inside a surrogate pair. Empty means no reason.
    /// </summary>
    /// <param name="reason">The reason as written; null for none.</param>
    /// <returns>The cleaned reason; empty when there is none.</returns>
    public static string Clean(string? reason)
    {
        if (string.IsNullOrEmpty(reason))
            return string.Empty;

        var builder = new StringBuilder(Math.Min(reason.Length, MaxLength + 1));
        bool pendingSpace = false;
        foreach (Rune rune in reason.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune) || category is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(rune.ToString());

            // Enough is kept to know the text needs cutting; the rest is never read.
            if (builder.Length > MaxLength)
                break;
        }

        if (builder.Length <= MaxLength)
            return builder.ToString();

        int keep = MaxLength - 1;
        if (char.IsHighSurrogate(builder[keep - 1]))
            keep--;
        return builder.ToString(0, keep) + Ellipsis;
    }
}
