// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Core.Changes;

/// <summary>
/// Reads the output of Spec 011 §8's <c>git log -z
/// --format=%ae%x00%ce%x00%(trailers:key=Co-authored-by,valueonly,unfold,separator=%x1f)%x00%B</c>.
/// </summary>
public static class CommitLog
{
    /// <summary>The longest message kept, in UTF-16 code units (§8).</summary>
    public const int MaxMessageLength = 8192;

    /// <summary>The most co-authors kept per commit (Spec 050 §3.1).</summary>
    public const int MaxCoAuthors = 20;

    /// <summary>The longest co-author address kept, in UTF-16 code units (Spec 050 §3.1).</summary>
    public const int MaxEmailLength = 320;

    private const int FieldsPerCommit = 4;

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>
    /// Splits the output on NUL, drops one trailing empty token, and reads groups of four: author
    /// email, committer email, co-authors, message (Spec 050 §3.1).
    /// </summary>
    /// <param name="output">git's standard output.</param>
    /// <returns>The commits in git's order; null when the token count isn't a multiple of four.</returns>
    public static IReadOnlyList<CommitInfo>? Parse(ReadOnlySpan<byte> output)
    {
        List<string> tokens = [.. Utf8.GetString(output).Split('\0')];
        if (tokens.Count > 0 && tokens[^1].Length == 0)
            tokens.RemoveAt(tokens.Count - 1);
        if (tokens.Count % FieldsPerCommit != 0)
            return null;

        List<CommitInfo> commits = new(tokens.Count / FieldsPerCommit);
        for (int i = 0; i < tokens.Count; i += FieldsPerCommit)
        {
            commits.Add(new CommitInfo(
                Email(tokens[i]),
                Email(tokens[i + 1]),
                CoAuthors(tokens[i + 2]),
                CutMessage(tokens[i + 3])));
        }

        return commits;
    }

    /// <summary>
    /// Trims a message at the end and cuts it to <see cref="MaxMessageLength"/> code units, never
    /// inside a surrogate pair.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The message as kept; may be empty.</returns>
    public static string CutMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string trimmed = message.TrimEnd();
        if (trimmed.Length <= MaxMessageLength)
            return trimmed;

        int length = MaxMessageLength;
        if (char.IsHighSurrogate(trimmed[length - 1]))
            length--;
        return trimmed[..length];
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Globalization",
        "CA1308:Normalize strings to uppercase",
        Justification = "Spec 050 §2 defines an email as lower-cased with ToLowerInvariant; it is compared, never round-tripped.")]
    private static string Email(string value) => value.Trim().ToLowerInvariant();

    // Each value keeps only the address in its last <…>; one without is dropped (Spec 050 §3.1).
    private static List<string> CoAuthors(string trailers)
    {
        List<string> emails = [];
        foreach (string value in trailers.Split('\u001f'))
        {
            int open = value.LastIndexOf('<');
            int close = open < 0 ? -1 : value.IndexOf('>', open + 1);
            if (close < 0)
                continue;

            string email = Email(value[(open + 1)..close]);
            if (email.Length == 0 || email.Length > MaxEmailLength)
                continue;

            emails.Add(email);
            if (emails.Count == MaxCoAuthors)
                break;
        }

        return emails;
    }
}
