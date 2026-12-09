// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Providers.Backfill;

/// <summary>Which runs a backfill lists (Spec 052 §7.1).</summary>
/// <param name="DefaultBranch">The branch whose runs are imported.</param>
/// <param name="Since">The oldest run start included; the listing stops before it.</param>
/// <param name="Until">The newest run start included (exclusive).</param>
public sealed record BackfillQuery(string DefaultBranch, DateTimeOffset Since, DateTimeOffset Until);

/// <summary>One past run, with every attempt (Spec 052 §7.1).</summary>
/// <param name="Run">
/// The values a live job of the run reads (Spec 008 §4). <see cref="RunContext.RunAttempt"/> is unused:
/// each job carries its own.
/// </param>
/// <param name="Event">The trigger (Spec 008 §3.2).</param>
/// <param name="RunStartedAt">The run's start, as a live job reads it.</param>
/// <param name="SourceId">Opaque to core; handed back to the source.</param>
public sealed record BackfillRun(RunContext Run, RunEvent Event, DateTimeOffset? RunStartedAt, string SourceId);

/// <summary>One job of one attempt of a run (Spec 052 §7.1).</summary>
/// <param name="RunAttempt">The run attempt, as a live job reads it; <see langword="null"/> where the provider has none.</param>
/// <param name="JobAttempt">The job attempt, as a live job reads it (Spec 052 §7.2).</param>
/// <param name="JobStartedAt">The job's start, as a live job reads it.</param>
/// <param name="Job">The job's identity (Spec 024), built with the live rules.</param>
/// <param name="Runner">The runner's facts (Spec 024).</param>
/// <param name="KeyIsExact">
/// Whether <paramref name="Job"/> and <paramref name="Runner"/> hold every key part <c>record</c>
/// would have read in that job (Spec 052 §6).
/// </param>
/// <param name="SourceId">Opaque to core; handed back to the source.</param>
/// <param name="AttemptStartedAt">
/// The start of the job's run attempt where the provider restarts the run clock per attempt
/// (GitHub, Spec 055 §5.4); <see langword="null"/>: the run's <see cref="BackfillRun.RunStartedAt"/>.
/// </param>
public sealed record BackfillJob(
    int? RunAttempt,
    string JobAttempt,
    DateTimeOffset? JobStartedAt,
    JobIdentity? Job,
    RunnerFacts? Runner,
    bool KeyIsExact,
    string SourceId,
    DateTimeOffset? AttemptStartedAt = null);

/// <summary>What fetching one job's results gave (Spec 052 §7.1).</summary>
/// <param name="State">The outcome.</param>
/// <param name="Reason">Why, for the verbose log; never a token or a body.</param>
public sealed record BackfillFetch(BackfillFetchState State, string? Reason);

/// <summary>The outcome of one job's fetch.</summary>
public enum BackfillFetchState
{
    /// <summary>Result files were written to the directory.</summary>
    Fetched,

    /// <summary>The job kept no results.</summary>
    NoResults,

    /// <summary>The job's results are past the provider's retention.</summary>
    Expired,

    /// <summary>The results couldn't be read; the run is retried next time.</summary>
    Failed,
}
