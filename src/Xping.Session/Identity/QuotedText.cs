// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Session.Identity;

/// <summary>
/// The one quoted form of a string or char value (Spec 002 §5.2): case IDs and the expected values
/// of static facts (Spec 003 §6.4) both write it, so the two can't drift.
/// </summary>
public static class QuotedText
{
    /// <summary>
    /// Appends <paramref name="text"/> between two <paramref name="quote"/> characters, with
    /// <c>\</c> and the quote escaped and control characters as <c>\n</c>, <c>\r</c>, <c>\t</c> or
    /// <c>\uxxxx</c> in lowercase hex.
    /// </summary>
    /// <param name="builder">Where to write.</param>
    /// <param name="text">The decoded value.</param>
    /// <param name="quote"><c>"</c> for a string, <c>'</c> for a char.</param>
    public static void Append(StringBuilder builder, string text, char quote)
    {
        if (builder is null)
            throw new ArgumentNullException(nameof(builder));
        if (text is null)
            throw new ArgumentNullException(nameof(text));

        builder.Append(quote);
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\':
                    builder.Append(@"\\");
                    break;
                case '\n':
                    builder.Append(@"\n");
                    break;
                case '\r':
                    builder.Append(@"\r");
                    break;
                case '\t':
                    builder.Append(@"\t");
                    break;
                default:
                    if (c == quote)
                        builder.Append('\\').Append(c);
                    else if (char.IsControl(c))
                        builder.Append(@"\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(c);
                    break;
            }
        }

        builder.Append(quote);
    }
}
