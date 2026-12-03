// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Identity;

/// <summary>
/// Fingerprint markers (Spec 002 §6.2): the comment marker <c>xping:fp &lt;value&gt;</c> and the
/// precedence between it and a native marker (attribute, annotation, decorator). Which syntax node
/// is "the test" is each analyzer's job; this is only the text and the rule.
/// </summary>
public static class FingerprintMarkers
{
    /// <summary>The marker keyword, lowercase, compared ordinal.</summary>
    public const string Keyword = "xping:fp";

    // Line comments only: a block comment never counts as a marker.
    private static readonly string[] LineCommentStarts = ["//", "--", "#"];

    /// <summary>Reads the fingerprint from one line comment.</summary>
    /// <param name="commentText">
    /// The whole comment, delimiter included: <c>// xping:fp 3f2b9c1e-…</c>, <c># xping:fp …</c>,
    /// <c>-- xping:fp …</c>.
    /// </param>
    /// <returns>The normalized fingerprint, or null when the comment is not a marker or has no value.</returns>
    public static string? ParseComment(string? commentText)
    {
        if (commentText is null)
            return null;

        string text = commentText.Trim();
        string? start = Array.Find(LineCommentStarts, s => text.StartsWith(s, StringComparison.Ordinal));
        if (start is null)
            return null;

        text = text.Substring(start.Length).Trim();
        if (!text.StartsWith(Keyword, StringComparison.Ordinal)
            || text.Length == Keyword.Length
            || !char.IsWhiteSpace(text[Keyword.Length]))
        {
            return null;
        }

        return Fingerprints.Normalize(text.Substring(Keyword.Length));
    }

    /// <summary>
    /// Applies the precedence: the native marker wins; markers that disagree are a conflict (XPD007)
    /// and keep the native value, or none when there is no native one. Two native markers that
    /// disagree are a conflict with no fingerprint, whatever the comments say (Spec 012 §6.3). The
    /// same value twice is not a conflict.
    /// </summary>
    /// <param name="natives">The values of the test's native markers; empty when it has none.</param>
    /// <param name="comments">The values of the test's comment markers (<see cref="ParseComment"/>).</param>
    /// <returns>The fingerprint to key the test by, and whether the markers disagreed.</returns>
    public static FingerprintResolution Resolve(IEnumerable<string?> natives, IEnumerable<string?> comments)
    {
        if (natives is null)
            throw new ArgumentNullException(nameof(natives));
        if (comments is null)
            throw new ArgumentNullException(nameof(comments));

        List<string> kept = Distinct(natives);
        List<string> values = Distinct(comments);

        if (kept.Count > 1)
            return new FingerprintResolution(null, Conflict: true);

        if (kept.Count == 1)
            return new FingerprintResolution(kept[0], values.Exists(v => !string.Equals(v, kept[0], StringComparison.Ordinal)));

        return values.Count switch
        {
            0 => new FingerprintResolution(null, Conflict: false),
            1 => new FingerprintResolution(values[0], Conflict: false),
            _ => new FingerprintResolution(null, Conflict: true),
        };
    }

    private static List<string> Distinct(IEnumerable<string?> values) =>
        [.. values.Select(Fingerprints.Normalize).OfType<string>().Distinct(StringComparer.Ordinal)];
}

/// <summary>The outcome of <see cref="FingerprintMarkers.Resolve"/>.</summary>
/// <param name="Fingerprint">The fingerprint to key the test by, or null.</param>
/// <param name="Conflict">Whether the markers disagreed (XPD007).</param>
public sealed record FingerprintResolution(string? Fingerprint, bool Conflict);
