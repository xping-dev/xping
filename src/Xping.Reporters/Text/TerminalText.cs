// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Buffers;
using System.Globalization;
using System.Text;

namespace Xping.Reporters.Text;

/// <summary>
/// Which characters a piece of recorded text may keep when it is written to a terminal.
/// </summary>
public enum TerminalCharset
{
    /// <summary>Everything but controls, line and paragraph separators, and format characters.</summary>
    Unicode,

    /// <summary>Printable ASCII only.</summary>
    Ascii,

    /// <summary>
    /// A command printed to be run: what <see cref="Unicode"/> keeps, in every glyph set. Replacing
    /// an <c>é</c> in a test name would make the command select nothing.
    /// </summary>
    Command,
}

/// <summary>
/// Makes recorded text safe to write to a terminal (Spec 034 §7).
/// </summary>
/// <remarks>
/// <para>
/// A test name, a message or a path is whatever the test author or the code under test wrote. An
/// escape sequence in one would recolour or rewrite the terminal, a line separator would forge a
/// row, and a bidi override would make the line read differently from what it holds.
/// </para>
/// <para>
/// One <c>?</c> per rune, so a cleaned value is never wider than the original. A lone surrogate is
/// not a rune and is replaced the same way.
/// </para>
/// <para>
/// By general category rather than by list. Cf holds every bidi control and invisible character,
/// tag characters included, and a category stays complete when Unicode adds one.
/// </para>
/// </remarks>
public static class TerminalText
{
    private const char Replacement = '?';

    /// <summary>
    /// Replaces every rune <paramref name="charset"/> does not allow with <c>?</c>, and breaks CI log
    /// commands in every charset (Spec 036 §8).
    /// </summary>
    /// <param name="text">The recorded text.</param>
    /// <param name="charset">What the text may keep.</param>
    /// <returns>The text, or the same instance when nothing needed replacing.</returns>
    public static string Printable(string text, TerminalCharset charset)
    {
        ArgumentNullException.ThrowIfNull(text);

        StringBuilder? cleaned = null;
        int index = 0;

        while (index < text.Length)
        {
            OperationStatus status = Rune.DecodeFromUtf16(text.AsSpan(index), out Rune rune, out int consumed);
            bool safe = status == OperationStatus.Done && !IsUnsafe(rune, charset);

            if (!safe)
                (cleaned ??= new StringBuilder(text.Length).Append(text, 0, index)).Append(Replacement);
            else
                cleaned?.Append(text, index, consumed);

            index += consumed;
        }

        return BreakLogCommands(cleaned?.ToString() ?? text);
    }

    /// <summary>
    /// Breaks the CI log commands a value could carry (Spec 036 §8): a <c>[</c> right after <c>##</c>
    /// or <c>##vso</c> anywhere (Azure DevOps matches <c>##vso[</c> anywhere in a line), and a leading
    /// <c>::</c> after white space (GitHub). One <c>?</c> each, so widths hold.
    /// </summary>
    private static string BreakLogCommands(string text)
    {
        // The runner trims with string.TrimStart, which removes every char.IsWhiteSpace character.
        int start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start]))
            start++;

        char[]? broken = null;
        if (start + 1 < text.Length && text[start] == ':' && text[start + 1] == ':')
        {
            broken = text.ToCharArray();
            broken[start] = Replacement;
        }

        int bracket = text.IndexOf('[', StringComparison.Ordinal);
        while (bracket >= 0)
        {
            ReadOnlySpan<char> before = text.AsSpan(0, bracket);

            // The Azure DevOps agent finds ##vso[ in any case.
            if (before.EndsWith("##", StringComparison.Ordinal) || before.EndsWith("##vso", StringComparison.OrdinalIgnoreCase))
                (broken ??= text.ToCharArray())[bracket] = Replacement;
            bracket = text.IndexOf('[', bracket + 1);
        }

        return broken is null ? text : new string(broken);
    }

    private static bool IsUnsafe(Rune rune, TerminalCharset charset) =>
        (charset == TerminalCharset.Ascii && rune.Value >= 0x80)
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
