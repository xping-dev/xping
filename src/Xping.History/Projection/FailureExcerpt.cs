// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Diagnostics;

namespace Xping.History.Projection;

/// <summary>
/// The opt-in failure message excerpt of a run file attempt (Spec 006 §5.3): redacted, normalized
/// as the signature does (Spec 001 §4 step 2), then cut.
/// </summary>
public static class FailureExcerpt
{
    /// <summary>The most UTF-16 code units of an excerpt, the trailing ellipsis included.</summary>
    public const int MaxLength = 200;

    private const char Ellipsis = '…';

    /// <summary>The excerpt of a raw failure message.</summary>
    /// <param name="message">The raw message.</param>
    /// <returns>The excerpt; null when there is nothing left to show.</returns>
    public static string? Of(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return null;

        // Redaction runs on the raw text: normalization would rewrite the shapes the patterns look for.
        string text = MessageNormaliser.Normalise(SecretScrubber.FailureExcerpts.Scrub(message));
        if (text.Length == 0)
            return null;

        if (text.Length <= MaxLength)
            return text;

        int keep = MaxLength - 1;
        if (char.IsHighSurrogate(text[keep - 1]))
            keep--;

        return string.Concat(text.AsSpan(0, keep), Ellipsis.ToString());
    }
}
