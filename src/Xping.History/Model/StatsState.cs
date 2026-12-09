// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Model;

/// <summary><c>stats/state.json</c> (Spec 006 §6.1): compaction state, written only by <c>compact</c>.</summary>
public sealed record StatsState
{
    /// <summary>The Xping CLI that wrote the file.</summary>
    public required HistoryProducer Producer { get; init; }

    /// <summary>When the compaction ran.</summary>
    public required DateTimeOffset CompactedAt { get; init; }

    /// <summary>The window size this compaction used, from 1.</summary>
    public required int Window { get; init; }

    /// <summary>The retention in days this compaction used, from 1.</summary>
    public required int RetainDays { get; init; }

    /// <summary>The latest retention cutoff that deleted a file; null until retention first deletes one.</summary>
    public DateTimeOffset? PrunedBefore { get; init; }

    /// <summary>
    /// How many folded run files retention has deleted over the history's life (Spec 083 §6), so a
    /// lifetime run count survives retention. Dropped pending runs don't count.
    /// </summary>
    public required long PrunedRuns { get; init; }

    /// <summary>The change files compaction has folded and deleted (Spec 083 §6); null until the first.</summary>
    public ChangeTotals? ChangeTotals { get; init; }

    /// <summary>
    /// The compaction cursor: every run file folded into the stats and still on the branch. A run
    /// file not listed is pending.
    /// </summary>
    public IReadOnlyList<FoldedRun> Folded { get; init; } = [];

    /// <summary>Every alias whose first-seen run has been folded (Spec 006 §8.2).</summary>
    public IReadOnlyList<AliasRecord> Aliases { get; init; } = [];
}

/// <summary>A run file folded into the stats.</summary>
/// <param name="Path">Its path, <c>runs/&lt;name&gt;.json</c>.</param>
/// <param name="StartedAt">Its <c>run.startedAt</c>.</param>
public sealed record FoldedRun(string Path, DateTimeOffset StartedAt);

/// <summary>A stored alias and what the fold decided for it (Spec 006 §8.2).</summary>
/// <param name="From">The FQN key.</param>
/// <param name="To">The fingerprint key.</param>
/// <param name="FirstSeen">The path of the run the pair was first seen in, kept after retention deletes it.</param>
/// <param name="FirstSeenAt">That run's <c>startedAt</c>.</param>
/// <param name="Status">What the fold decided.</param>
public sealed record AliasRecord(string From, string To, string FirstSeen, DateTimeOffset FirstSeenAt, AliasStatus Status);

/// <summary>What the fold decided for an alias (Spec 006 §8.2).</summary>
public enum AliasStatus
{
    /// <summary>Merged into the fingerprint key.</summary>
    Applied,

    /// <summary>Conflicts with a pair first seen in the same run; not applied.</summary>
    Ambiguous,

    /// <summary>Conflicts with a pair first seen in an earlier run; not applied.</summary>
    Superseded,

    /// <summary>Arrived in a late run; not applied.</summary>
    Late,
}
