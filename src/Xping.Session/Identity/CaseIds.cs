// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Xping.Session.Identity;

/// <summary>
/// Case IDs of parameterized tests (Spec 002 §5): parsed from a display name
/// (<see cref="FromDisplayName"/>) or written from the real arguments (<see cref="FromArguments"/>).
/// </summary>
public static class CaseIds
{
    // xUnit names its arguments: "a: 1, b: \"two\"". It writes "???" for a parameter it can't
    // name (an overload's, under VSTest), where its console writes the real name.
    private const string ArgumentName = @"(?:[\p{L}_][\p{L}\p{Nd}_]*|\?\?\?)";

    private static readonly Regex NamedStart = new("^" + ArgumentName + ": ", RegexOptions.CultureInvariant);

    private static readonly Regex NamedNext = new(@"\G\s*" + ArgumentName + ": ", RegexOptions.CultureInvariant);

    // NUnit prints these constants qualified (double.NaN); they are values, not type names.
    private static readonly string[] NumericConstantPrefixes = ["double.", "float.", "decimal."];

    private static readonly string[] Truncations = ["···", "…", "..."];

    /// <summary>Parses the case ID from a display name (§5.1), and says when it can't be trusted (§5.3).</summary>
    /// <param name="displayName">The raw display name.</param>
    /// <param name="escaping">The writer's escaping.</param>
    /// <returns>
    /// The case ID, or none when the name has no argument list (not parameterized, or a custom name
    /// per case). <see cref="CaseIdResult.Unsafe"/> is set for a truncated, type-name-only or
    /// unparsable list; only an unparsable one has no case ID.
    /// </returns>
    public static CaseIdResult FromDisplayName(string? displayName, DisplayNameEscaping escaping = DisplayNameEscaping.None)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return CaseIdResult.None;

        string text = DisplayNameText.Unescape(displayName!, escaping).Trim();
        if (!DisplayNameText.TryFindArgumentList(text, out int start))
            return new CaseIdResult(null, CaseIdUnsafeReason.Unparsable);
        if (start < 0)
            return CaseIdResult.None;

        string arguments = text.Substring(start + 1, text.Length - start - 2);
        if (arguments.Trim().Length == 0)
            return CaseIdResult.None;

        bool named = NamedStart.IsMatch(arguments.TrimStart());
        List<string> values = named ? NamedValues(arguments) : [arguments];

        CaseIdUnsafeReason? reason = null;
        if (values.Exists(IsTruncated))
            reason = CaseIdUnsafeReason.Truncated;
        else if (values.Exists(v => HasTypeNameOnly(v)))
            reason = CaseIdUnsafeReason.TypeNameOnly;

        string caseId = string.Join(",", values.Select(v => Canonical(named ? DecimalCommas(v) : v)));
        return new CaseIdResult(caseId, reason);
    }

    /// <summary>
    /// Writes the exact case ID from the real arguments (§5.2), in the invariant culture, so one
    /// test gets the same case IDs on every runtime and culture.
    /// </summary>
    /// <param name="arguments">The arguments, in order.</param>
    /// <returns>
    /// The case ID, or none for no arguments. <see cref="CaseIdUnsafeReason.TypeNameOnly"/> when an
    /// argument (or an element of one) prints only its type's name.
    /// </returns>
    public static CaseIdResult FromArguments(IReadOnlyList<object?>? arguments)
    {
        if (arguments is null || arguments.Count == 0)
            return CaseIdResult.None;

        bool typeNameOnly = false;
        StringBuilder caseId = new();
        for (int i = 0; i < arguments.Count; i++)
        {
            if (i > 0)
                caseId.Append(',');
            AppendArgument(caseId, arguments[i], ref typeNameOnly);
        }

        return new CaseIdResult(caseId.ToString(), typeNameOnly ? CaseIdUnsafeReason.TypeNameOnly : null);
    }

    // Each value of a named list, its name dropped. A comma separates only where the next name
    // follows, so de-DE "c: 3,5" stays one value.
    private static List<string> NamedValues(string arguments) =>
    [
        .. DisplayNameText
            .SplitTopLevel(arguments, i => NamedNext.IsMatch(arguments, i + 1))
            .Select(piece => piece.TrimStart())
            .Select(piece => piece.Substring(NamedStart.Match(piece).Length)),
    ];

    private static bool IsTruncated(string value)
    {
        string outside = DisplayNameText.MaskLiterals(value);
        return Array.Exists(Truncations, t => outside.Contains(t));
    }

    private static bool HasTypeNameOnly(string value)
    {
        foreach (string piece in DisplayNameText.SplitTopLevel(value))
        {
            string element = piece.Trim();
            if (element.Length >= 2 && element[0] == '[' && element[element.Length - 1] == ']')
            {
                if (HasTypeNameOnly(element.Substring(1, element.Length - 2)))
                    return true;
            }
            else if (IsTypeName(element)
                && !Array.Exists(NumericConstantPrefixes, p => element.StartsWith(p, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    // What Type.ToString() prints: dotted segments with an optional arity on any of them
    // (Ns.Box`1+Item), generic arguments after the last (List`1[System.Int32]), then array
    // suffixes ([], [][], [,]). The outer name must be dotted or carry an arity (§5.3); a generic
    // argument needn't.
    private static bool IsTypeName(string text)
    {
        int index = 0;
        return TryReadTypeName(text, ref index, dotted: true) && index == text.Length;
    }

    private static bool TryReadTypeName(string text, ref int index, bool dotted)
    {
        int segments = 0;
        bool generic = false;
        while (true)
        {
            int length = DisplayNameText.IdentifierLength(text, index);
            if (length == 0)
                return false;
            index += length;
            segments++;

            if (index < text.Length && text[index] == '`')
            {
                int digits = ++index;
                while (index < text.Length && IsAsciiDigit(text[index]))
                    index++;
                if (index == digits)
                    return false;
                generic = true;
            }

            if (index < text.Length && text[index] is '.' or '+')
            {
                index++;
                continue;
            }

            break;
        }

        if (dotted && segments < 2 && !generic)
            return false;

        if (generic && index + 1 < text.Length && text[index] == '[' && DisplayNameText.IsIdentifierStart(text[index + 1]))
        {
            index++;
            while (true)
            {
                if (!TryReadTypeName(text, ref index, dotted: false))
                    return false;
                if (index < text.Length && text[index] == ',')
                {
                    index++;
                    continue;
                }

                break;
            }

            if (index >= text.Length || text[index] != ']')
                return false;
            index++;
        }

        while (index < text.Length && text[index] == '[')
        {
            index++;
            while (index < text.Length && text[index] == ',')
                index++;
            if (index >= text.Length || text[index] != ']')
                return false;
            index++;
        }

        return true;
    }

    // xUnit separates named arguments with ", ", never ",", so outside literals a comma directly
    // between two digits is a decimal comma (de-DE "3,5").
    private static string DecimalCommas(string value)
    {
        StringBuilder result = new(value);
        for (int i = 0; i < value.Length; i++)
        {
            int literalEnd = DisplayNameText.LiteralEnd(value, i);
            if (literalEnd >= 0)
            {
                i = literalEnd;
                continue;
            }

            if (value[i] == ',' && i > 0 && i + 1 < value.Length && IsAsciiDigit(value[i - 1]) && IsAsciiDigit(value[i + 1]))
                result[i] = '.';
        }

        return result.ToString();
    }

    // Outside literals, whitespace runs go, except one space between two identifier or digit
    // characters ("10:30:00 AM"). Literals are kept exactly.
    private static string Canonical(string value)
    {
        string text = value.Trim();
        StringBuilder result = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int literalEnd = DisplayNameText.LiteralEnd(text, i);
            if (literalEnd >= 0)
            {
                result.Append(text, i, literalEnd - i + 1);
                i = literalEnd;
                continue;
            }

            if (!char.IsWhiteSpace(text[i]))
            {
                result.Append(text[i]);
                continue;
            }

            int next = i;
            while (next + 1 < text.Length && char.IsWhiteSpace(text[next + 1]))
                next++;
            if (result.Length > 0 && next + 1 < text.Length
                && IsWordCharacter(result[result.Length - 1]) && IsWordCharacter(text[next + 1]))
            {
                result.Append(' ');
            }

            i = next;
        }

        return result.ToString();
    }

    private static bool IsWordCharacter(char c) => DisplayNameText.IsIdentifierPart(c);

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    private static void AppendArgument(StringBuilder caseId, object? argument, ref bool typeNameOnly)
    {
        switch (argument)
        {
            case null:
                caseId.Append("null");
                break;
            case string text:
                AppendQuoted(caseId, text, '"');
                break;
            case char character:
                AppendQuoted(caseId, new string(character, 1), '\'');
                break;
            case bool flag:
                caseId.Append(flag ? "true" : "false");
                break;
            case double number:
                caseId.Append(FormatDouble(number));
                break;
            case float number:
                caseId.Append(FormatSingle(number));
                break;
            case Enum value:
                caseId.Append(value.ToString());
                break;
            case DateTime date:
                caseId.Append(date.ToString("O", CultureInfo.InvariantCulture));
                break;
            case DateTimeOffset date:
                caseId.Append(date.ToString("O", CultureInfo.InvariantCulture));
                break;
            case Guid id:
                caseId.Append(id.ToString("D", CultureInfo.InvariantCulture));
                break;
            case sbyte or byte or short or ushort or int or uint or long or ulong or decimal:
                caseId.Append(((IFormattable)argument).ToString(null, CultureInfo.InvariantCulture));
                break;
            case IEnumerable items:
                caseId.Append('[');
                bool first = true;
                foreach (object? item in items)
                {
                    if (!first)
                        caseId.Append(',');
                    first = false;
                    AppendArgument(caseId, item, ref typeNameOnly);
                }

                caseId.Append(']');
                break;
            default:
                string printed = (argument is IFormattable formattable
                    ? formattable.ToString(null, CultureInfo.InvariantCulture)
                    : argument.ToString()) ?? string.Empty;

                // object.ToString() prints the type's name: every instance would print alike.
                Type type = argument.GetType();
                if (string.Equals(printed, type.FullName, StringComparison.Ordinal)
                    || string.Equals(printed, type.ToString(), StringComparison.Ordinal))
                {
                    typeNameOnly = true;
                }

                caseId.Append(printed);
                break;
        }
    }

    // G17 and G9 round-trip and print the same digits on .NET Framework and .NET; "R" doesn't.
    // Negative zero is spelled out because .NET Framework prints it as "0".
    private static string FormatDouble(double number) =>
        number == 0 && double.IsNegativeInfinity(1 / number) ? "-0"
        : double.IsNaN(number) ? "NaN"
        : double.IsPositiveInfinity(number) ? "Infinity"
        : double.IsNegativeInfinity(number) ? "-Infinity"
        : number.ToString("G17", CultureInfo.InvariantCulture);

    private static string FormatSingle(float number) =>
        number == 0 && float.IsNegativeInfinity(1 / number) ? "-0"
        : float.IsNaN(number) ? "NaN"
        : float.IsPositiveInfinity(number) ? "Infinity"
        : float.IsNegativeInfinity(number) ? "-Infinity"
        : number.ToString("G9", CultureInfo.InvariantCulture);

    private static void AppendQuoted(StringBuilder caseId, string text, char quote)
    {
        caseId.Append(quote);
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\':
                    caseId.Append(@"\\");
                    break;
                case '\n':
                    caseId.Append(@"\n");
                    break;
                case '\r':
                    caseId.Append(@"\r");
                    break;
                case '\t':
                    caseId.Append(@"\t");
                    break;
                default:
                    if (c == quote)
                        caseId.Append('\\').Append(c);
                    else if (char.IsControl(c))
                        caseId.Append(@"\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        caseId.Append(c);
                    break;
            }
        }

        caseId.Append(quote);
    }
}

/// <summary>Why a case ID can't be trusted to tell cases apart (Spec 002 §5.3).</summary>
public enum CaseIdUnsafeReason
{
    /// <summary>The runner cut the arguments short (<c>···</c>, <c>…</c>, <c>...</c>).</summary>
    Truncated,

    /// <summary>An argument printed only its type's name.</summary>
    TypeNameOnly,

    /// <summary>The argument list's quotes or brackets don't balance.</summary>
    Unparsable,
}

/// <summary>A parsed or written case ID.</summary>
/// <param name="CaseId">The case ID, or null when the test has none.</param>
/// <param name="Unsafe">Why the case ID can't be trusted, or null.</param>
public sealed record CaseIdResult(string? CaseId, CaseIdUnsafeReason? Unsafe)
{
    /// <summary>No case ID: the test is not parameterized, or its cases have custom names.</summary>
    public static CaseIdResult None { get; } = new(null, null);
}
