// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;

namespace Xping.Core.Facts;

/// <summary>
/// The inline suppression comment (Spec 003 §7):
/// <c>// xping:ignore XP001, XP002: reason</c>. Which comments sit above or inside a test is each
/// analyzer's job; this is only the text.
/// </summary>
public static partial class InlineSuppressions
{
    /// <summary>The keyword, lowercase, compared ordinal.</summary>
    public const string Keyword = "xping:ignore";

    // Line comments only, the same starts as xping:fp: a block comment never counts.
    private static readonly string[] LineCommentStarts = ["//", "--", "#"];

    /// <summary>Reads one line comment.</summary>
    /// <param name="commentText">The whole comment, delimiter included (<c>// xping:ignore …</c>).</param>
    /// <returns>The rules and reason, or null when the comment isn't a suppression.</returns>
    public static InlineSuppression? Parse(string? commentText)
    {
        if (commentText is null)
            return null;

        string text = commentText.Trim();
        string? start = Array.Find(LineCommentStarts, s => text.StartsWith(s, StringComparison.Ordinal));
        if (start is null)
            return null;

        Match match = Pattern().Match(text[start.Length..].Trim());
        if (!match.Success)
            return null;

        List<string> rules = [.. match.Groups["rule"].Captures.Select(c => c.Value)];
        string? reason = match.Groups["reason"].Success ? match.Groups["reason"].Value.Trim() : null;
        return new InlineSuppression(rules, string.IsNullOrEmpty(reason) ? null : reason);
    }

    [GeneratedRegex(@"^xping:ignore\s+(?<rule>XP[0-9]{3})(?:\s*,\s*(?<rule>XP[0-9]{3}))*\s*(?::(?<reason>.*))?$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Pattern();
}

/// <summary>A parsed <c>xping:ignore</c> comment.</summary>
/// <param name="Rules">The rule IDs it names, as written.</param>
/// <param name="Reason">The reason, trimmed; null when the comment has none.</param>
public sealed record InlineSuppression(IReadOnlyList<string> Rules, string? Reason);
