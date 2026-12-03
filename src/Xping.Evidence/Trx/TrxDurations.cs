// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;

namespace Xping.Evidence.Trx;

/// <summary>Reads a TRX <c>duration</c> (Spec 021 §8).</summary>
internal static class TrxDurations
{
    /// <summary>Parses <c>[-][d.]hh:mm:ss[.fffffff]</c>.</summary>
    /// <param name="text">The attribute's value.</param>
    /// <returns>The duration, to the tick; absent when unreadable or negative.</returns>
    public static TimeSpan? Parse(string? text) =>
        text is not null
        && TimeSpan.TryParseExact(text.Trim(), "c", CultureInfo.InvariantCulture, out TimeSpan duration)
        && duration >= TimeSpan.Zero
            ? duration
            : null;
}
