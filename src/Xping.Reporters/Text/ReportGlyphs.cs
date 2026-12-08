// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Reporters.Text;

/// <summary>
/// The glyphs a text report draws, matched to what the terminal can render (Spec 034 §8).
/// </summary>
/// <remarks>
/// Windows conhost still defaults to code page 437 in some configurations, where these glyphs
/// render as mojibake. Degrading to ASCII keeps the report legible.
/// </remarks>
public sealed class ReportGlyphs
{
    private ReportGlyphs(string fail, string warning, string info, string suppressed, string bullet, TerminalCharset charset)
    {
        Fail = fail;
        Warning = warning;
        Info = info;
        Suppressed = suppressed;
        Bullet = bullet;
        Charset = charset;
    }

    /// <summary>Gets the Unicode glyphs, for terminals that can render them, files and UTF-8 logs.</summary>
    public static ReportGlyphs Unicode { get; } = new("✗", "⚠", "•", "○", "·", TerminalCharset.Unicode);

    /// <summary>Gets the ASCII fallback, for terminals that can't.</summary>
    public static ReportGlyphs Ascii { get; } = new("x", "!", "*", "o", "-", TerminalCharset.Ascii);

    /// <summary>Gets the marker of blocking findings and failing tests.</summary>
    public string Fail { get; }

    /// <summary>Gets the marker of warnings and of suppressions added in this change.</summary>
    public string Warning { get; }

    /// <summary>Gets the marker of info findings and changed expectations.</summary>
    public string Info { get; }

    /// <summary>Gets the marker of suppressed findings.</summary>
    public string Suppressed { get; }

    /// <summary>Gets the marker of an evidence line.</summary>
    public string Bullet { get; }

    /// <summary>Gets what recorded text printed beside these glyphs may keep.</summary>
    public TerminalCharset Charset { get; }

    /// <summary>The glyphs an output in <paramref name="encoding"/> can show.</summary>
    /// <param name="encoding">The output's encoding.</param>
    /// <returns><see cref="Unicode"/> for UTF-8 and UTF-16, otherwise <see cref="Ascii"/>.</returns>
    public static ReportGlyphs For(Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        bool unicode = encoding.CodePage is 65001 or 1200 or 1201 || encoding is UTF8Encoding or UnicodeEncoding;
        return unicode ? Unicode : Ascii;
    }
}
