// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.RegularExpressions;

namespace Xping.Evidence.Results;

/// <summary>Reads result-file timestamps (Spec 020 §8).</summary>
internal static partial class ResultTimestamps
{
    /// <summary>
    /// Reads an ISO 8601 date and time that carries <c>Z</c> or an offset, as UTC. Without one the
    /// time zone is unknown (Surefire writes local time in the same shape Gradle writes UTC), so the
    /// value is absent.
    /// </summary>
    /// <param name="text">The attribute's text.</param>
    /// <returns>The time in UTC, or <see langword="null"/>.</returns>
    public static DateTime? Parse(string? text)
    {
        if (text is null)
            return null;

        string value = text.Trim();
        if (!WithOffset().IsMatch(value))
            return null;

        return DateTimeOffset.TryParseExact(
            value,
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTimeOffset parsed)
            ? parsed.UtcDateTime
            : null;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex WithOffset();
}
