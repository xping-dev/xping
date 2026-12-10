// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Backfill;

/// <summary>
/// The backfill client's budgets (Spec 052 §7.4). The client the CLI passes to
/// <see cref="ICiProviderAdapter.CreateBackfillSource"/> enforces <see cref="RequestTimeout"/> and
/// never follows a redirect; a source enforces the other two.
/// </summary>
public static class BackfillHttp
{
    /// <summary>
    /// One request: the whole of a buffered one, the headers of one read as a stream. The client's own
    /// timeout, so a source doesn't apply it again.
    /// </summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Reading a download's body (a response read as a stream, with
    /// <see cref="HttpCompletionOption.ResponseHeadersRead"/>): the source cancels after it.
    /// </summary>
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The largest JSON body a source parses (Spec 047 §7). Over it: <see cref="BackfillFetchState.Failed"/>
    /// for a job, <see cref="BackfillSourceFailure.Unreachable"/> for a listing, or the run's failure where
    /// Spec 052 §7.2 allows it.
    /// </summary>
    public const long MaxJsonBytes = 8L * 1024 * 1024;
}
