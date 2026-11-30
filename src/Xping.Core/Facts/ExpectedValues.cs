// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Xping.Session.Identity;

namespace Xping.Core.Facts;

/// <summary>
/// The canonical form of literal expected values (Spec 003 §6.3, §6.4), so the same value written
/// two ways gets the same <see cref="ExpectedValue.Fingerprint"/>.
/// </summary>
public static partial class ExpectedValues
{
    // A folded number longer than this stays as <integer>e<exponent>: 1e300 isn't worth 301 digits.
    private const int MaxPlainLength = 40;

    /// <summary>
    /// Canonicalizes a numeric literal whose language suffix is already dropped: separators and a
    /// leading <c>+</c> removed, hex and binary in decimal, trailing fractional zeros and a trailing
    /// <c>.</c> removed, the exponent folded, <c>-0</c> as <c>0</c>.
    /// </summary>
    /// <param name="digits">The literal.</param>
    /// <returns>The canonical number, or <paramref name="digits"/> unchanged when it isn't a number.</returns>
    public static string Number(string digits)
    {
        ArgumentNullException.ThrowIfNull(digits);

        string text = digits.Replace("_", string.Empty, StringComparison.Ordinal);
        bool negative = false;
        if (text.Length > 0 && text[0] is '+' or '-')
        {
            negative = text[0] == '-';
            text = text[1..];
        }

        BigInteger coefficient;
        long exponent = 0;
        if (text.Length > 2 && text[0] == '0' && text[1] is 'x' or 'X')
        {
            if (!BigInteger.TryParse("0" + text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out coefficient))
                return digits;
        }
        else if (text.Length > 2 && text[0] == '0' && text[1] is 'b' or 'B')
        {
            if (!TryParseBinary(text[2..], out coefficient))
                return digits;
        }
        else if (!TryParseDecimal(text, out coefficient, out exponent))
        {
            return digits;
        }

        return Format(negative, coefficient, exponent);
    }

    /// <summary>A decoded string literal in its one quoted form: <c>"…"</c>, escaped as Spec 002 §5.2.</summary>
    /// <param name="decoded">The literal's value, the language's quoting undone.</param>
    /// <returns>The canonical form.</returns>
#pragma warning disable CA1720 // The names are the spec's (§6.4): a value of kind string, a value of kind char.
    public static string String(string decoded) => Quoted(decoded, '"');

    /// <summary>A decoded char literal in its one quoted form: <c>'…'</c>, escaped as Spec 002 §5.2.</summary>
    /// <param name="decoded">The literal's value, the language's quoting undone.</param>
    /// <returns>The canonical form.</returns>
    public static string Char(string decoded) => Quoted(decoded, '\'');
#pragma warning restore CA1720

    private static string Quoted(string decoded, char quote)
    {
        ArgumentNullException.ThrowIfNull(decoded);

        StringBuilder text = new(decoded.Length + 2);
        QuotedText.Append(text, decoded, quote);
        return text.ToString();
    }

    private static bool TryParseBinary(string bits, out BigInteger value)
    {
        value = BigInteger.Zero;
        foreach (char bit in bits)
        {
            if (bit is not ('0' or '1'))
                return false;
            value = (value << 1) + (bit - '0');
        }

        return true;
    }

    private static bool TryParseDecimal(string text, out BigInteger coefficient, out long exponent)
    {
        coefficient = BigInteger.Zero;
        exponent = 0;

        Match match = DecimalPattern().Match(text);
        if (!match.Success)
            return false;

        string whole = match.Groups["int"].Value;
        string fraction = match.Groups["frac"].Value;
        if (whole.Length + fraction.Length == 0)
            return false;

        int written = 0;
        if (match.Groups["exp"].Success
            && !int.TryParse(match.Groups["exp"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out written))
        {
            return false;
        }

        coefficient = BigInteger.Parse(whole + fraction, NumberStyles.None, CultureInfo.InvariantCulture);
        // In long: an exponent near int.MinValue would wrap around to a large positive one.
        exponent = (long)written - fraction.Length;
        return true;
    }

    // coefficient × 10^exponent, as plain decimal digits when that is short enough.
    private static string Format(bool negative, BigInteger coefficient, long exponent)
    {
        if (coefficient.IsZero)
            return "0";

        while (coefficient % 10 == 0)
        {
            coefficient /= 10;
            exponent++;
        }

        string digits = coefficient.ToString(CultureInfo.InvariantCulture);
        long plainLength = exponent >= 0 ? digits.Length + exponent
            : digits.Length > -exponent ? digits.Length + 1
            : 2 - exponent;

        string number;
        if (plainLength > MaxPlainLength)
            number = digits + "e" + exponent.ToString(CultureInfo.InvariantCulture);
        else if (exponent >= 0)
            number = digits + new string('0', (int)exponent);
        else if (digits.Length > -exponent)
            number = digits.Insert(digits.Length + (int)exponent, ".");
        else
            number = "0." + new string('0', (int)(-exponent - digits.Length)) + digits;

        return negative ? "-" + number : number;
    }

    [GeneratedRegex(@"^(?<int>[0-9]*)(?:\.(?<frac>[0-9]*))?(?:[eE](?<exp>[+-]?[0-9]+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPattern();
}
