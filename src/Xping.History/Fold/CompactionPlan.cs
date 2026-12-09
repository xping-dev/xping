// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using Xping.Core.Diagnostics;
using Xping.History.Model;
using Xping.History.Serialization;

namespace Xping.History.Fold;

/// <summary>
/// What one compaction changes (Spec 006 §7.6): the shards to write or delete, the run files to
/// delete and the new <c>state.json</c>. Empty when there is nothing to fold or prune; refused when
/// the history is damaged or of a newer major.
/// </summary>
public sealed class CompactionPlan
{
    internal CompactionPlan(
        CompactionRefusal? refusal,
        StatsState? state,
        IReadOnlyDictionary<string, StatsShard?> shards,
        IReadOnlyList<string> foldedRuns,
        IReadOnlyList<string> deletedRuns,
        IReadOnlyList<string> droppedRuns,
        IReadOnlyList<string> foldedChanges,
        IReadOnlyList<Diagnostic> diagnostics)
    {
        Refusal = refusal;
        State = state;
        Shards = shards;
        FoldedRuns = foldedRuns;
        DeletedRuns = deletedRuns;
        DroppedRuns = droppedRuns;
        FoldedChanges = foldedChanges;
        Diagnostics = diagnostics;
    }

    /// <summary>Why nothing may be written (exit 2, Spec 041); null when the plan can be committed.</summary>
    public CompactionRefusal? Refusal { get; }

    /// <summary>Whether compaction must stop without writing.</summary>
    [MemberNotNullWhen(true, nameof(Refusal))]
    public bool Refused => Refusal is not null;

    /// <summary>Whether there is nothing to commit: refused, or nothing eligible and nothing to prune.</summary>
    [MemberNotNullWhen(false, nameof(State))]
    public bool IsEmpty => State is null;

    /// <summary>The new <c>stats/state.json</c>; null when the plan is empty.</summary>
    public StatsState? State { get; }

    /// <summary>The shards to write, by path, ordinal; a null shard is deleted.</summary>
    public IReadOnlyDictionary<string, StatsShard?> Shards { get; }

    /// <summary>The run files folded by this compaction, ordinal.</summary>
    public IReadOnlyList<string> FoldedRuns { get; }

    /// <summary>The run files deleted: by retention, and <see cref="DroppedRuns"/>. Ordinal.</summary>
    public IReadOnlyList<string> DeletedRuns { get; }

    /// <summary>
    /// Pending run files started before <c>prunedBefore</c> (§10): deleted unfolded, since their job
    /// may already be in the counters. Ordinal.
    /// </summary>
    public IReadOnlyList<string> DroppedRuns { get; }

    /// <summary>
    /// The change files folded into <c>state.changeTotals</c> and deleted (Spec 083 §5.4): those
    /// recorded before the retention cutoff. Ordinal.
    /// </summary>
    public IReadOnlyList<string> FoldedChanges { get; }

    /// <summary>
    /// Why the plan is refused (<c>XPD013</c>, <c>XPD014</c>), or the invalid run files left as they
    /// are (<c>XPD013</c>, §7.6 step 3).
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// The changes for <c>IHistoryStore.CommitCompactionAsync</c>: every shard and <c>state.json</c>
    /// serialized, an empty fold marker for each run folded (§6.4), and a null for each file to delete.
    /// </summary>
    /// <returns>The changes by path; empty for an empty plan.</returns>
    /// <exception cref="HistoryWriteException">A file readers would reject, such as one over the size limit; the message names it.</exception>
    public IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> Changes() => Changes(HistoryJson.MaxFileBytes);

    /// <summary><see cref="Changes()"/> with another size limit, so tests can reach it without 64 MiB files.</summary>
    internal IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> Changes(int maxBytes)
    {
        var changes = new SortedDictionary<string, ReadOnlyMemory<byte>?>(StringComparer.Ordinal);
        if (IsEmpty)
            return changes;

        foreach (KeyValuePair<string, StatsShard?> shard in Shards)
        {
            // Not a conditional expression: its null would convert through byte[] to an empty memory.
            if (shard.Value is { } value)
                changes[shard.Key] = Write(shard.Key, () => HistoryJson.Write(value, State.Window, maxBytes));
            else
                changes[shard.Key] = null;
        }

        foreach (string run in DeletedRuns)
            changes[run] = null;
        foreach (string change in FoldedChanges)
            changes[change] = null;

        // The fold markers follow state.folded (§6.4): one for each run folded and kept, none for a run
        // retention deletes. A run folded and pruned in this compaction (backfill of old jobs) never
        // gets one; a dropped run was never folded and has none.
        var pruned = new HashSet<string>(DeletedRuns.Except(DroppedRuns, StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (string run in FoldedRuns.Where(r => !pruned.Contains(r)))
            changes[HistoryPaths.FoldMarker(run)] = ReadOnlyMemory<byte>.Empty;
        foreach (string run in pruned.Except(FoldedRuns, StringComparer.Ordinal))
            changes[HistoryPaths.FoldMarker(run)] = null;

        changes[HistoryPaths.State] = Write(HistoryPaths.State, () => HistoryJson.Write(State, maxBytes));
        return changes;
    }

    private static ReadOnlyMemory<byte> Write(string path, Func<byte[]> write)
    {
        try
        {
            return write();
        }
        catch (HistoryWriteException ex)
        {
            throw new HistoryWriteException($"{path}: {ex.Message}", ex);
        }
    }
}

/// <summary>Why compaction refuses to write (Spec 006 §7.6 step 0).</summary>
public enum CompactionRefusal
{
    /// <summary>
    /// <c>meta.json</c>, <c>state.json</c> or a shard is invalid, or shards exist without
    /// <c>state.json</c>. Folding over it would double-count runs or lose counters.
    /// </summary>
    DamagedHistory,

    /// <summary>A file is of a newer major: an older CLI never rewrites a newer tree.</summary>
    NewerMajor,
}
