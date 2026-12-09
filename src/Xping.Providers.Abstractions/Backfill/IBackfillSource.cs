// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Runs;

namespace Xping.Providers.Backfill;

/// <summary>
/// A provider's past runs, their jobs and the jobs' result files (Spec 052 §7). Built by
/// <see cref="ICiProviderAdapter.CreateBackfillSource"/>; called one request at a time.
/// </summary>
public interface IBackfillSource
{
    /// <summary>The provider the runs come from.</summary>
    CiProvider Provider { get; }

    /// <summary>
    /// The default branch's push, scheduled and manual runs (Spec 052 §5.1), newest first by run start;
    /// paged by the source, stopping at <see cref="BackfillQuery.Since"/>.
    /// </summary>
    /// <param name="query">The branch and range.</param>
    /// <param name="ct">Cancels the listing.</param>
    /// <returns>The runs.</returns>
    /// <exception cref="BackfillSourceException">The provider refused, rate-limited or couldn't be reached.</exception>
    IAsyncEnumerable<BackfillRun> ListRunsAsync(BackfillQuery query, CancellationToken ct);

    /// <summary>Every job of every attempt of the run that may hold test results, in start order.</summary>
    /// <param name="run">A run <see cref="ListRunsAsync"/> returned.</param>
    /// <param name="ct">Cancels the listing.</param>
    /// <returns>The jobs.</returns>
    /// <exception cref="BackfillSourceException">The provider refused, rate-limited or couldn't be reached.</exception>
    Task<IReadOnlyList<BackfillJob>> ListJobsAsync(BackfillRun run, CancellationToken ct);

    /// <summary>
    /// Writes the job's result files into <paramref name="directory"/>. Never throws for a job without
    /// results or with expired ones.
    /// </summary>
    /// <param name="job">A job <see cref="ListJobsAsync"/> returned.</param>
    /// <param name="directory">An empty directory the caller owns.</param>
    /// <param name="ct">Cancels the fetch.</param>
    /// <returns>What was fetched.</returns>
    /// <exception cref="BackfillSourceException">Spec 052 §5.3's causes: the walk stops.</exception>
    Task<BackfillFetch> FetchAsync(BackfillJob job, string directory, CancellationToken ct);
}
