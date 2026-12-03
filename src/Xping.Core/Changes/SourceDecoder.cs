// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Facts;

namespace Xping.Core.Changes;

/// <summary>One side of a changed file as loaded: its text, or why it has none (Spec 011 §7).</summary>
/// <param name="Text">The decoded text; null when <paramref name="Omitted"/> is set.</param>
/// <param name="Omitted">Why there is no text; null when <paramref name="Text"/> is set.</param>
public sealed record LoadedSide(string? Text, ContentOmitted? Omitted)
{
    /// <summary>A side with text.</summary>
    /// <param name="text">The decoded text.</param>
    /// <returns>The side.</returns>
    public static LoadedSide WithText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new LoadedSide(text, null);
    }

    /// <summary>A side without text.</summary>
    /// <param name="reason">Why.</param>
    /// <returns>The side.</returns>
    public static LoadedSide Without(ContentOmitted reason) => new(null, reason);
}

/// <summary>Turns a blob's bytes into source text (Spec 011 §7.4).</summary>
public static class SourceDecoder
{
    /// <summary>How far git looks for a NUL byte to call a file binary.</summary>
    public const int BinaryProbeLength = 8000;

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly Encoding Utf16Le = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false);
    private static readonly Encoding Utf16Be = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false);

    /// <summary>
    /// Decodes a blob. A UTF-8, UTF-16 LE or UTF-16 BE BOM picks the encoding and is dropped. Without
    /// one, a NUL byte in the first 8 000 bytes makes the side <see cref="ContentOmitted.Binary"/>;
    /// otherwise UTF-8, invalid bytes replaced with U+FFFD. CRLF becomes LF; a lone CR stays.
    /// </summary>
    /// <param name="bytes">The blob.</param>
    /// <returns>The side.</returns>
    public static LoadedSide Decode(ReadOnlySpan<byte> bytes)
    {
        string text;
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            text = Utf8.GetString(bytes[3..]);
        }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            text = Utf16Le.GetString(bytes[2..]);
        }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            text = Utf16Be.GetString(bytes[2..]);
        }
        else
        {
            if (bytes[..Math.Min(bytes.Length, BinaryProbeLength)].Contains((byte)0))
                return LoadedSide.Without(ContentOmitted.Binary);
            text = Utf8.GetString(bytes);
        }

        // Only CR before LF goes, so every other character keeps its line and column, and an
        // autocrlf checkout reads the same as its blob.
        return LoadedSide.WithText(text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
