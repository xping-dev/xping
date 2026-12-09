// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Serialization;
using Xping.History.Verification.Internals;

namespace Xping.History.Verification;

/// <summary>
/// Verifies a history ref (Spec 084 §4): walks every commit once, oldest first, checks that run and
/// change files are only added, replays every compaction, accepts rollbacks, and checks every file at
/// the verified commit. Pure over an <see cref="IHistoryLog"/>: the same history and clock give the
/// same report.
/// </summary>
public static class HistoryVerifier
{
    /// <summary>Verifies the chain ending at <paramref name="upTo"/>, or at <paramref name="tip"/>.</summary>
    /// <param name="log">The history ref's commits.</param>
    /// <param name="tip">The fetched tip.</param>
    /// <param name="upTo">
    /// Where to stop (Spec 041's snapshot); null for the tip. Not on the tip's chain: the ref was
    /// rewritten, and nothing else is checked.
    /// </param>
    /// <param name="now">When the verification started: a compaction dated more than an hour later is a mismatch.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The report. Never throws for bad content; IO errors from the log propagate.</returns>
    public static Task<HistoryVerification> VerifyAsync(
        IHistoryLog log, string tip, string? upTo, DateTimeOffset now, CancellationToken cancellationToken) =>
        VerifyAsync(log, tip, upTo, now, HistoryJson.MaxFileBytes, cancellationToken);

    /// <summary>As the public overload, with the replay's size limit set, so tests reach it without 64 MiB files.</summary>
    internal static Task<HistoryVerification> VerifyAsync(
        IHistoryLog log, string tip, string? upTo, DateTimeOffset now, int maxFileBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(tip);
        return new VerifierWalk(log, now, maxFileBytes, cancellationToken).RunAsync(tip, upTo);
    }
}
