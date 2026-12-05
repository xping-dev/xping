// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Buffers;
using System.Globalization;
using System.Text;
using Xping.Reporters.Layout;

namespace Xping.Reporters.Markdown;

/// <summary>
/// Makes text from a check result inert in Markdown (Spec 035 §7): code spans stay code, everything
/// else is escaped, and mentions, references and autolinks are broken.
/// </summary>
/// <remarks>
/// Every string in a result is untrusted: test names, paths, branch names, PR text quoted in a
/// message, suppression reasons, and in Spec 051 the whole file. The rendered body must show the
/// same text a terminal would, with no live markup, mention, reference or link.
/// </remarks>
public static class MarkdownText
{
    // U+FFFD and U+2060, by code point: both are invisible or look alike in an editor.
    private const char Replacement = (char)0xFFFD;
    private const char WordJoiner = (char)0x2060;

    /// <summary>
    /// Text that may hold code spans (messages, evidence texts, policy signals, diagnostic messages):
    /// each code span written again with <see cref="CodeSpan.Of"/>, the rest through <see cref="Escape"/>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Inert Markdown on one line.</returns>
    public static string Inline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string clean = Printable(text);

        StringBuilder written = new(clean.Length + 16);
        int plainStart = 0;
        int i = 0;
        while (i < clean.Length)
        {
            if (clean[i] != '`')
            {
                i++;
                continue;
            }

            int length = RunLength(clean, i);
            int close = Closing(clean, i + length, length);
            if (close < 0)
            {
                // An unmatched run is plain text (CommonMark): Escape backslashes it.
                i += length;
                continue;
            }

            written.Append(EscapeClean(clean[plainStart..i]));
            written.Append(CodeSpan.Of(Stripped(clean[(i + length)..close])));
            i = close + length;
            plainStart = i;
        }

        written.Append(EscapeClean(clean[plainStart..]));
        return written.ToString();
    }

    /// <summary>
    /// A value shown as code (a name, path, location, branch, SHA, reason): one code span on one line.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The code span.</returns>
    public static string Code(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // A newline would end the span and let what follows render live.
        return CodeSpan.Of(Printable(value));
    }

    /// <summary>
    /// A value outside a code span (a rule ID, rule title, version): no HTML, no Markdown, and no
    /// mention, reference, autolink or emoji shortcode can start.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Inert Markdown on one line.</returns>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return EscapeClean(Printable(text));
    }

    /// <summary>
    /// Replaces each Cc, Cf, Zl and Zp rune, and each lone surrogate, with U+FFFD: no line break, bidi
    /// control or zero-width character survives.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The text, or the same instance when nothing needed replacing.</returns>
    internal static string Printable(string text)
    {
        StringBuilder? cleaned = null;
        int index = 0;
        while (index < text.Length)
        {
            OperationStatus status = Rune.DecodeFromUtf16(text.AsSpan(index), out Rune rune, out int consumed);
            bool safe = status == OperationStatus.Done
                && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

            if (!safe)
                (cleaned ??= new StringBuilder(text.Length).Append(text, 0, index)).Append(Replacement);
            else
                cleaned?.Append(text, index, consumed);

            index += consumed;
        }

        return cleaned?.ToString() ?? text;
    }

    private static string EscapeClean(string text)
    {
        if (text.Length == 0)
            return text;

        StringBuilder escaped = new(text.Length * 2);
        foreach (char c in text)
        {
            switch (c)
            {
                case '<':
                    escaped.Append("&lt;");
                    break;
                case '>':
                    escaped.Append("&gt;");
                    break;
                case '&':
                    escaped.Append("&amp;");
                    break;
                case '\\' or '`' or '*' or '_' or '[' or ']' or '{' or '}' or '(' or ')'
                    or '#' or '+' or '-' or '=' or '.' or '!' or '|' or '~' or '$':
                    escaped.Append('\\').Append(c);
                    break;
                default:
                    escaped.Append(c);
                    break;
            }

            // Renderers find mentions, references and autolinks in text after Markdown is parsed,
            // where a backslash is already gone: the joiner breaks them and renders as nothing.
            if (c is '@' or '#' or '!' or '~' or '$' or '%' or '&' or ':' or '.' or '-')
                escaped.Append(WordJoiner);
        }

        return escaped.ToString();
    }

    // The next run of exactly `length` backticks from `start`, or -1.
    private static int Closing(string text, int start, int length)
    {
        int search = start;
        while (search < text.Length)
        {
            if (text[search] != '`')
            {
                search++;
                continue;
            }

            int run = RunLength(text, search);
            if (run == length)
                return search;
            search += run;
        }

        return -1;
    }

    private static int RunLength(string text, int start)
    {
        int end = start;
        while (end < text.Length && text[end] == '`')
            end++;
        return end - start;
    }

    // CommonMark's strip: one space off each end when both ends have one and it isn't all spaces.
    private static string Stripped(string content) =>
        content.Length >= 2 && content[0] == ' ' && content[^1] == ' ' && content.AsSpan().Trim(' ').Length > 0
            ? content[1..^1]
            : content;
}
