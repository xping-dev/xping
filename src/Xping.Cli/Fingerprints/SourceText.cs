// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Cli.Fingerprints;

/// <summary>
/// A file read as bytes and decoded for the writer (Spec 042 §4.3): the encoding Spec 011 §7.4
/// picks (the BOM, else UTF-8), line ends kept as they are (§11.1).
/// </summary>
/// <param name="Bytes">The file as read.</param>
/// <param name="Text">The decoded text; Spec 011's lossy decode when <paramref name="Encoding"/> is null.</param>
/// <param name="Encoding">
/// The encoding to write the file back with, BOM included when it had one; null when the text
/// doesn't encode back to the same bytes (invalid UTF-8, a lone surrogate).
/// </param>
internal sealed record SourceText(byte[] Bytes, string Text, Encoding? Encoding)
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Decodes a file's bytes.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The text and the encoding to write it back with.</returns>
    public static SourceText Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        (Encoding strict, Encoding lossy, int preamble) = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (
                (Encoding)new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
                (Encoding)new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false),
                3),
            [0xFF, 0xFE, ..] => (
                new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
                new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false),
                2),
            [0xFE, 0xFF, ..] => (
                new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
                new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false),
                2),
            _ => (StrictUtf8, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false), 0),
        };

        try
        {
            string text = strict.GetString(bytes, preamble, bytes.Length - preamble);

            // A strict decode can still not come back the same (an odd UTF-16 length): compare.
            if (Encode(text, strict).AsSpan().SequenceEqual(bytes))
                return new SourceText(bytes, text, strict);
        }
        catch (DecoderFallbackException)
        {
            // Falls through to the lossy decode below.
        }
        catch (EncoderFallbackException)
        {
            // Falls through to the lossy decode below.
        }

        return new SourceText(bytes, lossy.GetString(bytes, preamble, bytes.Length - preamble), null);
    }

    /// <summary>The bytes of <paramref name="text"/> in <paramref name="encoding"/>, its BOM first when it has one.</summary>
    /// <param name="text">The text.</param>
    /// <param name="encoding">The encoding.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Encode(string text, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(encoding);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
    }
}
