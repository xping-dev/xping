// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Session.Identity;

/// <summary>How a writer escaped the display name it reports (Spec 002 §5.1).</summary>
public enum DisplayNameEscaping
{
    /// <summary>As the framework printed it.</summary>
    None,

    /// <summary>
    /// Escaped once more with backslashes (<c>\"</c>, <c>\\</c>), as xUnit's own writers do: the
    /// in-process runner, its MTP reports and the v2 console.
    /// </summary>
    Backslash,
}

/// <summary>
/// The scanning both <see cref="TestNames"/> and <see cref="CaseIds"/> rely on: literals and
/// brackets in a display name, so a <c>)</c> or <c>,</c> inside <c>"x)y"</c> never counts.
/// </summary>
internal static class DisplayNameText
{
    /// <summary>Undoes one level of a writer's escaping.</summary>
    /// <param name="text">The display name as the report gives it.</param>
    /// <param name="escaping">The writer's escaping.</param>
    /// <returns>The display name as the framework printed it.</returns>
    public static string Unescape(string text, DisplayNameEscaping escaping)
    {
        if (escaping != DisplayNameEscaping.Backslash || text.IndexOf('\\') < 0)
            return text;

        // Only the two characters the writers escape: anything else after a backslash was already
        // in the framework's text (an escaped "\n" inside a string literal) and stays.
        StringBuilder result = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] is '\\' or '"')
                i++;
            result.Append(text[i]);
        }

        return result.ToString();
    }

    /// <summary>
    /// Finds the argument list: the depth-0 <c>(</c> whose matching <c>)</c> is the last character,
    /// scanning outside literals.
    /// </summary>
    /// <param name="text">The display name, unescaped and trimmed.</param>
    /// <param name="start">The index of the list's <c>(</c>, or -1.</param>
    /// <returns>
    /// False when the text ends with <c>)</c> but its quotes or brackets don't balance: it has an
    /// argument list nobody can read. True otherwise, with <paramref name="start"/> -1 when there
    /// is no list.
    /// </returns>
    public static bool TryFindArgumentList(string text, out int start)
    {
        start = -1;
        bool endsWithList = text.Length > 0 && text[text.Length - 1] == ')';
        Stack<char> open = new();
        int depthZeroOpen = -1;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            int literalEnd = LiteralEnd(text, i);
            if (literalEnd >= 0)
            {
                i = literalEnd;
                continue;
            }

            if (literalEnd == Unterminated)
                return !endsWithList;

            switch (c)
            {
                case '(' or '[' or '{':
                    if (c == '(' && open.Count == 0)
                        depthZeroOpen = i;
                    open.Push(c);
                    break;

                case ')' or ']' or '}':
                    if (open.Count == 0 || open.Pop() != Opener(c))
                        return !endsWithList;
                    if (c == ')' && open.Count == 0 && i == text.Length - 1)
                        start = depthZeroOpen;
                    break;

                default:
                    break;
            }
        }

        return open.Count == 0 || !endsWithList;
    }

    /// <summary>Returned by <see cref="LiteralEnd"/> for a <c>"</c> that is never closed.</summary>
    public const int Unterminated = -2;

    /// <summary>
    /// Whether a literal starts at <paramref name="index"/>, and where it ends. String literals are
    /// <c>"…"</c> with <c>\"</c> and <c>\\</c> inside. A <c>'</c> starts a literal only when a
    /// character literal follows (<c>'a'</c>, <c>'\n'</c>, <c>'A'</c>), so an apostrophe in a
    /// custom display name (<c>Customer's cart</c>) is plain text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="index">The position to look at.</param>
    /// <returns>The index of the closing quote; -1 when no literal starts here; <see cref="Unterminated"/>.</returns>
    public static int LiteralEnd(string text, int index)
    {
        char c = text[index];
        if (c == '"')
        {
            for (int j = index + 1; j < text.Length; j++)
            {
                if (text[j] == '\\')
                    j++;
                else if (text[j] == '"')
                    return j;
            }

            return Unterminated;
        }

        if (c != '\'' || index + 2 >= text.Length)
            return -1;

        if (text[index + 1] != '\\')
            return text[index + 2] == '\'' && text[index + 1] != '\'' ? index + 2 : -1;

        // An escape: '\n', '\'', '\\', 'A'. The longest is six characters between the quotes.
        for (int j = index + 3; j < text.Length && j <= index + 8; j++)
        {
            if (text[j] == '\'')
                return j;
        }

        return -1;
    }

    /// <summary>Splits at the commas outside literals and brackets.</summary>
    /// <param name="text">The text.</param>
    /// <param name="isSeparator">Whether the comma at the given index separates; null for every one.</param>
    /// <returns>The pieces, untrimmed.</returns>
    public static List<string> SplitTopLevel(string text, Func<int, bool>? isSeparator = null)
    {
        List<string> pieces = [];
        int depth = 0;
        int from = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int literalEnd = LiteralEnd(text, i);
            if (literalEnd >= 0)
            {
                i = literalEnd;
                continue;
            }

            switch (text[i])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ',' when depth == 0 && (isSeparator is null || isSeparator(i)):
                    pieces.Add(text.Substring(from, i - from));
                    from = i + 1;
                    break;
                default:
                    break;
            }
        }

        pieces.Add(text.Substring(from));
        return pieces;
    }

    /// <summary>The text with every literal emptied (<c>""</c>, <c>''</c>), so a search sees only what is outside them.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The masked text.</returns>
    public static string MaskLiterals(string text)
    {
        StringBuilder masked = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int literalEnd = LiteralEnd(text, i);
            if (literalEnd >= 0)
            {
                masked.Append(text[i]).Append(text[i]);
                i = literalEnd;
            }
            else
            {
                masked.Append(text[i]);
            }
        }

        return masked.ToString();
    }

    /// <summary>Whether the text is one C# identifier, as metadata names it (no <c>@</c>).</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for an identifier.</returns>
    public static bool IsIdentifier(string text)
    {
        if (text.Length == 0 || !IsIdentifierStart(text[0]))
            return false;
        for (int i = 1; i < text.Length; i++)
        {
            if (!IsIdentifierPart(text[i]))
                return false;
        }

        return true;
    }

    /// <summary>Whether a character can start a C# identifier.</summary>
    /// <param name="c">The character.</param>
    /// <returns>True for a letter or <c>_</c>.</returns>
    public static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    /// <summary>Whether a character can continue a C# identifier.</summary>
    /// <param name="c">The character.</param>
    /// <returns>True for a letter, digit, <c>_</c> or a combining or formatting character.</returns>
    public static bool IsIdentifierPart(char c) =>
        char.IsLetterOrDigit(c) || c == '_' || char.GetUnicodeCategory(c)
            is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.ConnectorPunctuation
            or UnicodeCategory.Format;

    /// <summary>The length of the identifier starting at <paramref name="index"/>, or 0.</summary>
    /// <param name="text">The text.</param>
    /// <param name="index">Where to start.</param>
    /// <returns>The length.</returns>
    public static int IdentifierLength(string text, int index)
    {
        if (index >= text.Length || !IsIdentifierStart(text[index]))
            return 0;
        int end = index + 1;
        while (end < text.Length && IsIdentifierPart(text[end]))
            end++;
        return end - index;
    }

    /// <summary>The index of the <c>&gt;</c> that closes the <c>&lt;</c> at <paramref name="index"/>, or -1.</summary>
    /// <param name="text">The text.</param>
    /// <param name="index">The index of a <c>&lt;</c>.</param>
    /// <returns>The index, or -1 when it is never closed.</returns>
    public static int AngleEnd(string text, int index)
    {
        int depth = 0;
        for (int i = index; i < text.Length; i++)
        {
            if (text[i] == '<')
            {
                depth++;
            }
            else if (text[i] == '>' && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static char Opener(char closer) => closer switch
    {
        ')' => '(',
        ']' => '[',
        _ => '{',
    };
}
