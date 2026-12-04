// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.History.Model;

namespace Xping.History.Projection;

/// <summary>What the projection needs besides the sessions (Spec 006 §5.1).</summary>
public sealed record RunProjectionOptions
{
    /// <summary>The Xping CLI writing the file.</summary>
    public required HistoryProducer Producer { get; init; }

    /// <summary>The job fields sessions don't carry.</summary>
    public required RunJob Job { get; init; }

    /// <summary>
    /// The current job's CI run attempt (Spec 006 §5.1), from Spec 008's context; null when the
    /// provider has none. Only attempts of sessions with this run attempt are projected (§5.2 step 1),
    /// and it is written as <c>run.runAttempt</c>, never read from a session.
    /// </summary>
    public int? RunAttempt { get; init; }

    /// <summary>When <c>record</c> writes the file. Information only; never decides order.</summary>
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>Whether <c>xping backfill</c> writes the file.</summary>
    public bool Backfilled { get; init; }

    /// <summary>Whether attempts keep a redacted failure message excerpt (Spec 006 §5.3).</summary>
    public FailureMessages FailureMessages { get; init; } = FailureMessages.None;

    /// <summary>
    /// The aliases already in <c>stats/state.json</c>, left out of the run file (Spec 006 §8.1).
    /// Empty when the history couldn't be read, so every alias is listed.
    /// </summary>
    public IReadOnlyCollection<RunAlias> StoredAliases { get; init; } = [];
}
