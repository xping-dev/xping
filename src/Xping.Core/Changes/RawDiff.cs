// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Core.Changes;

/// <summary>A path as git printed it: bytes that may not be UTF-8 (Spec 011 §5, §9).</summary>
/// <param name="Text">The path, or null when its bytes aren't valid UTF-8.</param>
/// <param name="Display">The path escaped for a message: invalid bytes and control characters as <c>\xHH</c>, <c>\</c> doubled.</param>
public sealed record RawPath(string? Text, string Display)
{
    /// <summary>Reads a path from git's bytes.</summary>
    /// <param name="bytes">The path's bytes.</param>
    /// <returns>The path.</returns>
    public static RawPath FromBytes(ReadOnlySpan<byte> bytes)
    {
        string? text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            text = null;
        }

        return new RawPath(text, PathText.Escape(bytes));
    }

    /// <summary>A path known to be text.</summary>
    /// <param name="text">The path.</param>
    /// <returns>The path.</returns>
    public static RawPath FromText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new RawPath(text, PathText.Escape(text));
    }

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
}

/// <summary>One entry of <c>git diff --raw -z --no-abbrev</c> (Spec 011 §5).</summary>
/// <param name="OldMode">The base side's mode, six octal digits; <c>000000</c> when absent.</param>
/// <param name="NewMode">The head side's mode.</param>
/// <param name="OldBlobId">The base side's blob id; all zeros when absent.</param>
/// <param name="NewBlobId">The head side's blob id; all zeros when absent or not in the index (working tree).</param>
/// <param name="Status">The status letter: <c>A</c>, <c>M</c>, <c>D</c>, <c>R</c>, <c>C</c>, <c>T</c> or <c>U</c>.</param>
/// <param name="Score">The similarity score of a rename or copy; null otherwise.</param>
/// <param name="Path">The path; the destination of a rename or copy.</param>
/// <param name="OldPath">The source of a rename or copy; null otherwise.</param>
public sealed record RawDiffEntry(
    string OldMode,
    string NewMode,
    string OldBlobId,
    string NewBlobId,
    char Status,
    int? Score,
    RawPath Path,
    RawPath? OldPath);

/// <summary>Reads <c>git diff --raw -z --no-abbrev</c> output (Spec 011 §5).</summary>
public static class RawDiffParser
{
    /// <summary>Splits the output into entries, in git's order.</summary>
    /// <param name="output">git's standard output.</param>
    /// <returns>The entries.</returns>
    /// <exception cref="FormatException">The output isn't raw diff output.</exception>
    public static IReadOnlyList<RawDiffEntry> Parse(ReadOnlySpan<byte> output)
    {
        List<RawDiffEntry> entries = [];
        while (!output.IsEmpty)
        {
            ReadOnlySpan<byte> header = Next(ref output);
            if (header.IsEmpty && output.IsEmpty)
                break;

            // :100644 100644 <old> <new> M
            string text = Encoding.ASCII.GetString(header);
            string[] fields = text.Length > 0 && text[0] == ':' ? text[1..].Split(' ') : [];
            if (fields.Length != 5 || fields[4].Length == 0)
                throw new FormatException($"Not a raw diff entry: '{PathText.Escape(header)}'.");

            char status = fields[4][0];
            int? score = null;
            if (fields[4].Length > 1)
            {
                if (!int.TryParse(fields[4].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int value))
                    throw new FormatException($"Not a raw diff status: '{fields[4]}'.");
                score = value;
            }

            if (output.IsEmpty)
                throw new FormatException("A raw diff entry has no path.");
            RawPath first = RawPath.FromBytes(Next(ref output));
            RawPath path = first;
            RawPath? oldPath = null;
            if (status is 'R' or 'C')
            {
                if (output.IsEmpty)
                    throw new FormatException("A raw diff rename has no destination path.");
                oldPath = first;
                path = RawPath.FromBytes(Next(ref output));
            }

            entries.Add(new RawDiffEntry(fields[0], fields[1], fields[2], fields[3], status, score, path, oldPath));
        }

        return entries;
    }

    private static ReadOnlySpan<byte> Next(ref ReadOnlySpan<byte> output)
    {
        int nul = output.IndexOf((byte)0);
        ReadOnlySpan<byte> token = nul < 0 ? output : output[..nul];
        output = nul < 0 ? [] : output[(nul + 1)..];
        return token;
    }
}

/// <summary>Escapes paths for messages, so a control, format or separator character or a bad byte can't forge output.</summary>
internal static class PathText
{
    public static string Escape(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new(bytes.Length);
        while (!bytes.IsEmpty)
        {
            if (Rune.DecodeFromUtf8(bytes, out Rune rune, out int consumed) == System.Buffers.OperationStatus.Done)
            {
                Append(text, rune);
                bytes = bytes[consumed..];
            }
            else
            {
                text.Append(CultureInfo.InvariantCulture, $"\\x{bytes[0]:X2}");
                bytes = bytes[1..];
            }
        }

        return text.ToString();
    }

    public static string Escape(string path)
    {
        StringBuilder text = new(path.Length);
        foreach (Rune rune in path.EnumerateRunes())
            Append(text, rune);
        return text.ToString();
    }

    private static void Append(StringBuilder text, Rune rune)
    {
        if (rune.Value == '\\')
            text.Append(@"\\");
        else if (Rune.IsControl(rune) && rune.Value <= 0xFF)
            text.Append(CultureInfo.InvariantCulture, $"\\x{rune.Value:X2}");
        else if (IsInvisible(rune) && rune.IsBmp)
            text.Append(CultureInfo.InvariantCulture, $"\\u{rune.Value:X4}");
        else if (IsInvisible(rune))
            text.Append(CultureInfo.InvariantCulture, $"\\U{rune.Value:X8}");
        else
            text.Append(rune.ToString());
    }

    // Format characters (bidi overrides and isolates, zero-width marks) and line or paragraph
    // separators change how the rest of a message renders without showing themselves.
    private static bool IsInvisible(Rune rune) => Rune.GetUnicodeCategory(rune) is
        UnicodeCategory.Control or UnicodeCategory.Format
        or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
