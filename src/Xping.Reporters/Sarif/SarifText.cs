// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Reporters.Markdown;

namespace Xping.Reporters.Sarif;

/// <summary>
/// Makes text from a check result inert in a SARIF log (Spec 037 §7). A code-scanning UI may show
/// a string as text, as Markdown or in a PR annotation.
/// </summary>
internal static class SarifText
{
    /// <summary>
    /// Step 1 only: each Cc, Cf, Zl and Zp character becomes U+FFFD. For plain strings SARIF never
    /// parses for links or placeholders (<c>justification</c>, an unknown rule's <c>name</c>).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The text with no line break, bidi control or zero-width character.</returns>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return MarkdownText.Printable(text);
    }

    /// <summary>
    /// A plain-text message (<c>message.text</c>, a notification): <see cref="Clean"/>, then
    /// <c>\</c>, <c>[</c> and <c>]</c> escaped with a backslash, then braces doubled. Code spans keep
    /// their backticks; no word joiners.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>A message no consumer reads as an embedded link or a placeholder.</returns>
    public static string Plain(string text)
    {
        string clean = Clean(text);
        StringBuilder plain = new(clean.Length + 8);
        foreach (char c in clean)
        {
            // SARIF 2.1.0 §3.11.6 reads [text](target) in a plain message as a link; escaped
            // brackets are shown as brackets.
            if (c is '\\' or '[' or ']')
                plain.Append('\\');
            plain.Append(c);

            // §3.11.5: a consumer that formats placeholders must not read {0} in a test name as one.
            if (c is '{' or '}')
                plain.Append(c);
        }

        return plain.ToString();
    }

    /// <summary>
    /// A <c>message.markdown</c> part: <see cref="MarkdownText.Inline"/> (code spans stay code, the
    /// rest escaped, mentions broken), then braces doubled.
    /// </summary>
    /// <param name="text">Text that may hold code spans.</param>
    /// <returns>Inert Markdown on one line.</returns>
    public static string Markdown(string text) => Braces(MarkdownText.Inline(text));

    private static string Braces(string text) =>
        text.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);
}
