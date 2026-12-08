// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Findings;
using Xping.Reporters.Markdown;

namespace Xping.Reporters.Summary;

/// <summary>
/// Makes a Code Quality description plain and inert (Spec 036 §6.3). GitLab escapes HTML in the
/// widget, so nothing is escaped: a backslash or an entity would show.
/// </summary>
internal static class CodeQualityText
{
    // By code point: it is invisible in an editor.
    private const char WordJoiner = (char)0x2060;

    /// <summary>
    /// <c>&lt;ruleId&gt; &lt;title&gt;: &lt;message&gt;</c>, each value made printable and cut at 200
    /// units before it is joined, then <see cref="Plain"/> over the whole.
    /// </summary>
    public static string Description(string ruleId, string title, string message) =>
        Plain(Value(ruleId) + " " + Value(title) + ": " + Value(message));

    /// <summary>
    /// Each Cc, Cf, Zl and Zp character becomes U+FFFD, and U+2060 WORD JOINER follows every
    /// character that could start a mention, reference or autolink (Spec 035 §7's list), code spans
    /// included: GitLab may render the description as Markdown.
    /// </summary>
    public static string Plain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string clean = MarkdownText.Printable(text);

        StringBuilder joined = new(clean.Length + 16);
        foreach (char c in clean)
        {
            joined.Append(c);
            if (c is '@' or '#' or '!' or '~' or '$' or '%' or '&' or ':' or '.' or '-')
                joined.Append(WordJoiner);
        }

        return joined.ToString();
    }

    // FindingText's cut keeps a code span whole or drops it; a value without one is cut plainly.
    private static string Value(string value) => FindingText.Sentence(MarkdownText.Printable(value));
}
