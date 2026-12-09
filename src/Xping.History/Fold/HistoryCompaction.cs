// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.History.Fold.Internals;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;

namespace Xping.History.Fold;

/// <summary>
/// Plans a compaction (Spec 006 §7.6): folds the runs past the settle time into the stats, applies
/// aliases and retention. Pure: no IO, no clock. Spec 041 runs <c>history verify</c> first, then this,
/// then <c>IHistoryStore.CommitCompactionAsync</c>.
/// </summary>
public static class HistoryCompaction
{
    /// <summary>
    /// How long after its job started a run becomes eligible (§7.6 step 2), so a run started before an
    /// eligible one has normally landed. Fixed in code. Six hours, the longest a hosted job runs on
    /// GitHub and Azure DevOps: shorter than a day, so a daily compaction leaves at most about a day of
    /// pending runs for <c>check</c> to read (FU-006-0001), not two.
    /// </summary>
    public static TimeSpan SettleTime { get; } = TimeSpan.FromHours(6);

    /// <summary>Reads what a compaction needs from a snapshot, in two batches, and plans it.</summary>
    /// <param name="snapshot">The history.</param>
    /// <param name="options">The settings.</param>
    /// <param name="now">The time the compaction runs.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The plan.</returns>
    public static async Task<CompactionPlan> PlanAsync(
        IHistorySnapshot snapshot, HistoryOptions options, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(options);

        (HistoryRead<HistoryMeta>? meta, HistoryRead<StatsState>? state) =
            await HistoryFiles.ReadHeadAsync(snapshot, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<string> shardPaths = HistoryFiles.Shards(snapshot);
        if (meta is { IsValid: false } || state is { IsValid: false })
        {
            return Plan(
                meta,
                state,
                new Dictionary<string, HistoryRead<StatsShard>>(),
                new Dictionary<string, HistoryRead<RunFile>>(),
                new Dictionary<string, HistoryRead<ChangeFile>>(),
                options,
                now);
        }

        IReadOnlyList<string> runPaths = HistoryFiles.Pending(snapshot, state?.Value);
        IReadOnlyList<string> changePaths = HistoryFiles.Changes(snapshot);
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> files =
            await snapshot.ReadManyAsync([.. shardPaths, .. runPaths, .. changePaths], cancellationToken).ConfigureAwait(false);

        // Without state.json, Plan refuses any shard; the window only matters for reading it.
        int window = state?.Value?.Window ?? options.Window;
        var shards = new Dictionary<string, HistoryRead<StatsShard>>(StringComparer.Ordinal);
        foreach (string path in shardPaths)
        {
            if (files.TryGetValue(path, out ReadOnlyMemory<byte> content))
                shards[path] = HistoryJson.ReadShard(content, path, window);
        }

        var runs = new Dictionary<string, HistoryRead<RunFile>>(StringComparer.Ordinal);
        foreach (string path in runPaths)
        {
            if (files.TryGetValue(path, out ReadOnlyMemory<byte> content))
                runs[path] = HistoryJson.ReadRun(content, path);
        }

        var changes = new Dictionary<string, HistoryRead<ChangeFile>>(StringComparer.Ordinal);
        foreach (string path in changePaths)
        {
            if (files.TryGetValue(path, out ReadOnlyMemory<byte> content))
                changes[path] = HistoryJson.ReadChange(content, path);
        }

        return Plan(meta, state, shards, runs, changes, options, now);
    }

    /// <summary>Plans a compaction over files already read.</summary>
    /// <param name="meta"><c>meta.json</c>; null when absent.</param>
    /// <param name="state"><c>stats/state.json</c>; null when absent (nothing compacted yet).</param>
    /// <param name="shards">Every shard on the branch, by path, read with the stored window.</param>
    /// <param name="runs">The run files, by path. Those already in <c>state.folded</c> are ignored.</param>
    /// <param name="changes">Every file under <c>changes/</c>, by path (Spec 083 §5.4).</param>
    /// <param name="options">The settings.</param>
    /// <param name="now">The time the compaction runs; truncated to whole milliseconds, UTC.</param>
    /// <returns>The plan: refused, empty, or the changes.</returns>
    public static CompactionPlan Plan(
        HistoryRead<HistoryMeta>? meta,
        HistoryRead<StatsState>? state,
        IReadOnlyDictionary<string, HistoryRead<StatsShard>> shards,
        IReadOnlyDictionary<string, HistoryRead<RunFile>> runs,
        IReadOnlyDictionary<string, HistoryRead<ChangeFile>> changes,
        HistoryOptions options,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(shards);
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Window, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.RetainDays, 1);

        // compactedAt is stored to the millisecond: planning with the same truncated time lets
        // Spec 084's replay plan exactly what this compaction planned.
        now = DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds());

        // Step 0: refuse a damaged or newer history.
        if (Refusal(meta, state, shards, runs, changes) is { } refused)
            return refused;

        StatsState? stored = state?.Value;
        var folded = new HashSet<string>(stored?.Folded.Select(f => f.Path) ?? [], StringComparer.Ordinal);

        // Step 3: invalid run files are reported and left alone.
        List<Diagnostic> diagnostics = [];
        List<PendingRun> pending = [];
        foreach (KeyValuePair<string, HistoryRead<RunFile>> run in runs.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            if (folded.Contains(run.Key))
                continue;
            if (run.Value.IsValid)
                pending.Add(new PendingRun(run.Key, run.Value.Value));
            else if (run.Value.Diagnostic is { } diagnostic)
                diagnostics.Add(diagnostic);
        }

        pending.Sort((a, b) => a.Position.CompareTo(b.Position));

        // Step 1: a pending run before prunedBefore may already be in the counters (§10).
        DateTimeOffset? prunedBefore = stored?.PrunedBefore;
        List<string> dropped = [.. pending.Where(r => r.File.Run.StartedAt < prunedBefore).Select(r => r.Path)];
        pending.RemoveAll(r => r.File.Run.StartedAt < prunedBefore);

        // Step 2.
        DateTimeOffset settled = now - SettleTime;
        List<PendingRun> eligible = [.. pending.Where(r => r.File.Run.StartedAt <= settled)];

        // Steps 4 and 5.
        AliasResolution aliases = AliasResolution.Resolve(stored?.Aliases ?? [], pending);
        var walk = new FoldWalk(options.Window, aliases);
        foreach (KeyValuePair<string, HistoryRead<StatsShard>> shard in shards.OrderBy(s => s.Key, StringComparer.Ordinal))
            walk.Load(shard.Key, shard.Value.Value!);
        walk.Walk(eligible);

        // Step 6: retention, after this compaction's folding.
        DateTimeOffset cutoff = now.AddDays(-options.RetainDays);
        List<FoldedRun> allFolded = [.. stored?.Folded ?? [], .. eligible.Select(r => new FoldedRun(r.Path, r.File.Run.StartedAt))];
        List<string> pruned = [.. allFolded.Where(f => f.StartedAt < cutoff).Select(f => f.Path)];
        if (pruned.Count > 0 && (prunedBefore is null || cutoff > prunedBefore))
            prunedBefore = cutoff;

        // Step 6, change files (Spec 083 §5.4): those recorded before the cutoff are folded into
        // changeTotals and deleted; invalid ones are reported and left, as invalid run files. So is
        // one whose counts would overflow the totals.
        var changeTally = new ChangeTally();
        if (stored?.ChangeTotals is { } storedTotals)
            changeTally.Add(storedTotals);
        List<string> oldChanges = [];
        foreach (KeyValuePair<string, HistoryRead<ChangeFile>> change in changes.OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            if (!change.Value.IsValid)
            {
                if (change.Value.Diagnostic is { } diagnostic)
                    diagnostics.Add(diagnostic);
            }
            else if (change.Value.Value.RecordedAt < cutoff)
            {
                if (changeTally.TryAdd(change.Value.Value))
                {
                    oldChanges.Add(change.Key);
                }
                else
                {
                    diagnostics.Add(DiagnosticCodes.Create(
                        DiagnosticCodes.HistoryFileInvalid,
                        $"History file {change.Key} is invalid and is not used: its counts overflow the change totals.",
                        change.Key));
                }
            }
        }

        if (eligible.Count == 0 && pruned.Count == 0 && dropped.Count == 0 && oldChanges.Count == 0)
            return new CompactionPlan(null, null, new Dictionary<string, StatsShard?>(), [], [], [], [], diagnostics);

        // Step 7.
        var eligiblePaths = new HashSet<string>(eligible.Select(r => r.Path), StringComparer.Ordinal);
        var newState = new StatsState
        {
            Producer = options.Producer,
            CompactedAt = now,
            Window = options.Window,
            RetainDays = options.RetainDays,
            PrunedBefore = prunedBefore,

            // Every run retention deletes was folded, here or before; dropped runs never were (§6).
            PrunedRuns = (stored?.PrunedRuns ?? 0) + pruned.Count,
            ChangeTotals = changeTally.ToTotals(),
            Folded = [.. allFolded.Where(f => f.StartedAt >= cutoff).OrderBy(f => f.Path, StringComparer.Ordinal)],

            // A pair is stored when its first-seen run is folded; pairs seen only in runs still
            // pending are read from those runs again next time (§8.2).
            Aliases =
            [
                .. aliases.Stored,
                .. aliases.Candidates.Where(c => eligiblePaths.Contains(c.FirstSeen.Path)).Select(c => c.ToRecord()),
            ],
        };

        return new CompactionPlan(
            null,
            newState,
            Shards(walk, shards),
            [.. eligiblePaths.Order(StringComparer.Ordinal)],
            [.. pruned.Concat(dropped).Order(StringComparer.Ordinal)],
            dropped.Order(StringComparer.Ordinal).ToArray(),
            [.. oldChanges],
            diagnostics);
    }

    private static SortedDictionary<string, StatsShard?> Shards(
        FoldWalk walk, IReadOnlyDictionary<string, HistoryRead<StatsShard>> existing)
    {
        ILookup<string, EntryBuilder> byShard = walk.Entries.ToLookup(e => HistoryPaths.Shard(e.Key), StringComparer.Ordinal);
        var shards = new SortedDictionary<string, StatsShard?>(StringComparer.Ordinal);
        foreach (string path in walk.Dirty)
        {
            StatsEntry[] entries = [.. byShard[path].Select(e => e.ToEntry())];
            if (entries.Length > 0)
                shards[path] = new StatsShard { Entries = entries };

            // An empty shard isn't written; one that became empty is deleted.
            else if (existing.ContainsKey(path))
                shards[path] = null;
        }

        return shards;
    }

    private static CompactionPlan? Refusal(
        HistoryRead<HistoryMeta>? meta,
        HistoryRead<StatsState>? state,
        IReadOnlyDictionary<string, HistoryRead<StatsShard>> shards,
        IReadOnlyDictionary<string, HistoryRead<RunFile>> runs,
        IReadOnlyDictionary<string, HistoryRead<ChangeFile>> changes)
    {
        Diagnostic?[] all =
        [
            meta?.Diagnostic,
            state?.Diagnostic,
            .. shards.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Value.Diagnostic),
            .. runs.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Value.Diagnostic),
            .. changes.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Value.Diagnostic),
        ];

        Diagnostic[] newer = [.. all.OfType<Diagnostic>().Where(d => d.Code == DiagnosticCodes.HistoryVersionUnsupported)];
        if (newer.Length > 0)
            return Refused(CompactionRefusal.NewerMajor, newer);

        List<Diagnostic> damaged =
        [
            .. new[] { meta?.Diagnostic, state?.Diagnostic }.OfType<Diagnostic>(),
            .. shards.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Value.Diagnostic).OfType<Diagnostic>(),
        ];

        if (state is null && shards.Count > 0)
        {
            damaged.Add(DiagnosticCodes.Create(
                DiagnosticCodes.HistoryFileInvalid,
                $"History file {HistoryPaths.State} is missing while shards exist, so the stats can't be trusted.",
                HistoryPaths.State));
        }

        return damaged.Count > 0 ? Refused(CompactionRefusal.DamagedHistory, damaged) : null;
    }

    private static CompactionPlan Refused(CompactionRefusal refusal, IReadOnlyList<Diagnostic> diagnostics) =>
        new(refusal, null, new Dictionary<string, StatsShard?>(), [], [], [], [], diagnostics);
}
