// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xping.History.Fold;
using Xping.History.Fold.Internals;
using Xping.History.Model;
using Xping.History.Serialization;

namespace Xping.History.Verification.Internals;

/// <summary>
/// One verification (Spec 084 §4). Each commit is judged against its first parent as stored, so one
/// bad commit is reported once and later good commits still pass.
/// </summary>
internal sealed class VerifierWalk
{
    private static readonly IReadOnlyDictionary<string, string> NoFiles = new Dictionary<string, string>(StringComparer.Ordinal);

    private readonly IHistoryLog _log;
    private readonly DateTimeOffset _now;
    private readonly int _maxFileBytes;
    private readonly CancellationToken _cancellationToken;
    private readonly ParsedBlobs _blobs;

    // Mismatches not cleared by a rollback, with the index of their commit, in walk order.
    private readonly List<(int Index, HistoryMismatch Mismatch)> _mismatches = [];

    // The latest good commit for each meta.json and stats/ (§4.5), so a rollback is one map read.
    private readonly Dictionary<string, int> _goodByHead = new(StringComparer.Ordinal);

    // Every add of a run or change file: a rollback keeps the first add after its target.
    private readonly Dictionary<string, List<(int Index, string Blob)>> _adds = new(StringComparer.Ordinal);

    // The commits since the last one that changed stats/: where a compaction may have been planned (§4.3 step 5).
    private readonly List<SinceStats> _sinceStats = [];

    private readonly List<HistoryRollbackSeen> _rolledBack = [];
    private (int Index, IReadOnlyDictionary<string, string> Tree)? _target;
    private IReadOnlyList<HistoryCommit> _chain = [];
    private int _compactions;
    private int _rebuilt;
    private int _walked;

    public VerifierWalk(IHistoryLog log, DateTimeOffset now, int maxFileBytes, CancellationToken cancellationToken)
    {
        _log = log;
        _now = now;
        _maxFileBytes = maxFileBytes;
        _cancellationToken = cancellationToken;
        _blobs = new ParsedBlobs(log, cancellationToken);
    }

    public async Task<HistoryVerification> RunAsync(string tip, string? upTo)
    {
        IReadOnlyList<HistoryCommit> chain = await _log.ChainAsync(tip, _cancellationToken).ConfigureAwait(false);
        if (upTo is not null)
        {
            int end = chain.Select(c => c.Sha).ToList().IndexOf(upTo);
            if (end < 0)
            {
                HistoryMismatch rewritten = new(upTo, HistoryMismatchKind.Rewritten, null, "is not on the history ref any more; the ref was rewritten");
                return new HistoryVerification(false, false, upTo, null, 0, 0, 0, 0, [rewritten], [], []);
            }

            chain = [.. chain.Take(end + 1)];
        }

        _chain = chain;
        string verified = chain.Count > 0 ? chain[^1].Sha : upTo ?? tip;
        try
        {
            IReadOnlyDictionary<string, string> tree = NoFiles;
            for (int i = 0; i < chain.Count; i++)
            {
                _walked = i + 1;
                IReadOnlyDictionary<string, string> current = await TreeAsync(chain[i].Sha).ConfigureAwait(false);
                await JudgeAsync(i, tree, current).ConfigureAwait(false);
                tree = current;
            }

            List<HistoryMismatch> invalid = await CheckFilesAsync(tree).ConfigureAwait(false);
            string? lastGood = _mismatches.Count > 0
                ? (_mismatches[0].Index > 0 ? chain[_mismatches[0].Index - 1].Sha : null)
                : (invalid.Count > 0 ? verified : null);

            List<HistoryMismatch> mismatches = [.. _mismatches.Select(m => m.Mismatch), .. invalid];
            return new HistoryVerification(
                mismatches.Count == 0, false, verified, lastGood, chain.Count, _compactions, _rebuilt, tree.Count, mismatches, _rolledBack, []);
        }
        catch (NewerMajorException ex)
        {
            return new HistoryVerification(false, true, verified, null, _walked, _compactions, _rebuilt, 0, [], _rolledBack, [ex.Diagnostic]);
        }
    }

    private async Task JudgeAsync(int index, IReadOnlyDictionary<string, string> parent, IReadOnlyDictionary<string, string> tree)
    {
        HistoryCommit commit = _chain[index];
        TreeDiff diff = TreeDiff.Of(parent, tree);
        foreach (string path in diff.Added.Where(IsRunOrChange))
        {
            if (!_adds.TryGetValue(path, out List<(int, string)>? adds))
                _adds[path] = adds = [];
            adds.Add((index, tree[path]));
        }

        List<HistoryMismatch> found = [];
        int target = -1;
        if (!diff.IsEmpty)
        {
            // While a mismatch is unresolved, a rollback that only restores a deleted file looks like an append.
            bool tried = _mismatches.Count > 0;
            if (tried)
                target = await RollbackTargetAsync(index, tree).ConfigureAwait(false);

            if (target < 0)
            {
                found = diff.Touches(HistoryPaths.State)
                    ? await JudgeCompactionAsync(index, parent, tree).ConfigureAwait(false)
                    : await JudgeAppendAsync(commit.Sha, parent, tree, diff).ConfigureAwait(false);
                if (found.Count > 0 && !tried)
                    target = await RollbackTargetAsync(index, tree).ConfigureAwait(false);
                if (target >= 0)
                    found.Clear();
            }
        }

        if (target >= 0)
        {
            // The target is good, so every mismatch left is of a commit after it.
            _mismatches.Clear();
            if (target < index - 1)
                _rolledBack.Add(new HistoryRollbackSeen(commit.Sha, _chain[target].Sha, _chain[target + 1].Sha, _chain[index - 1].Sha));
        }

        if (commit.ParentCount > 1)
        {
            found.Add(new HistoryMismatch(
                commit.Sha, HistoryMismatchKind.Merge, null, $"has {commit.ParentCount.ToString(CultureInfo.InvariantCulture)} parents; history is linear"));
        }

        foreach (HistoryMismatch mismatch in found.OrderBy(m => m.Path ?? string.Empty, StringComparer.Ordinal))
            _mismatches.Add((index, mismatch));

        if (target >= 0 || diff.All.Any(p => p.StartsWith(HistoryPaths.Stats, StringComparison.Ordinal)))
            _sinceStats.Clear();
        else
            _sinceStats.Add(new SinceStats(index, found.Count == 0, [.. diff.Added.Where(p => HistoryFiles.IsRun(p) || IsChange(p))]));

        if (_mismatches.Count == 0 && tree.ContainsKey(HistoryPaths.Meta))
            _goodByHead[HeadKey(tree)] = index;

        Retain(tree);
    }

    private async Task<List<HistoryMismatch>> JudgeAppendAsync(
        string sha, IReadOnlyDictionary<string, string> parent, IReadOnlyDictionary<string, string> tree, TreeDiff diff)
    {
        List<HistoryMismatch> found = [];
        bool first = parent.Count == 0;
        foreach (string path in diff.Added)
        {
            if (path == HistoryPaths.Meta && !first)
                found.Add(new(sha, HistoryMismatchKind.Meta, path, "added meta.json after the first commit with history files"));
            else if (IsStats(path))
                found.Add(new(sha, HistoryMismatchKind.Stats, path, $"added {path} without a compaction"));
        }

        foreach (string path in diff.Changed)
        {
            if (path == HistoryPaths.Meta)
                found.Add(new(sha, HistoryMismatchKind.Meta, path, "changed meta.json"));
            else if (IsStats(path))
                found.Add(new(sha, HistoryMismatchKind.Stats, path, $"changed {path} without a compaction"));
            else
                found.Add(new(sha, HistoryMismatchKind.Edited, path, $"changed {path}; run and change files are never edited"));
        }

        List<(string Path, string Blob)> deleted = [];
        foreach (string path in diff.Deleted)
        {
            if (path == HistoryPaths.Meta)
                found.Add(new(sha, HistoryMismatchKind.Meta, path, "deleted meta.json"));
            else if (IsStats(path))
                found.Add(new(sha, HistoryMismatchKind.Stats, path, $"deleted {path} without a compaction"));
            else
                deleted.Add((path, parent[path]));
        }

        // Deleting an invalid file is allowed: the fold never reads one (Spec 006 §7.6 step 3).
        IReadOnlySet<string> valid = await _blobs.ValidAsync(deleted).ConfigureAwait(false);
        foreach ((string path, _) in deleted.Where(d => valid.Contains(d.Path)))
            found.Add(new(sha, HistoryMismatchKind.Deleted, path, $"deleted {path} outside a compaction"));

        if (first && !tree.ContainsKey(HistoryPaths.Meta))
            found.Add(new(sha, HistoryMismatchKind.Meta, HistoryPaths.Meta, "added history files without meta.json"));

        return found;
    }

    private async Task<List<HistoryMismatch>> JudgeCompactionAsync(
        int index, IReadOnlyDictionary<string, string> parent, IReadOnlyDictionary<string, string> tree)
    {
        string sha = _chain[index].Sha;
        if (!tree.TryGetValue(HistoryPaths.State, out string? stateBlob))
            return [new(sha, HistoryMismatchKind.Stats, HistoryPaths.State, $"deleted {HistoryPaths.State}, so there is nothing to replay")];

        HistoryRead<StatsState> read = await _blobs.StateAsync(stateBlob).ConfigureAwait(false);
        if (!read.IsValid)
            return [new(sha, HistoryMismatchKind.Compaction, HistoryPaths.State, $"{HistoryPaths.State}, it is invalid: {read.Reason}")];

        StatsState state = read.Value;
        if (state.CompactedAt > _now.AddHours(1))
            return [new(sha, HistoryMismatchKind.Future, HistoryPaths.State, $"has compactedAt {ReplayDifferences.Time(state.CompactedAt)}, after this run")];

        // The reader bounds neither, and the plan's date arithmetic throws outside DateTimeOffset's range.
        if (!Plannable(state.CompactedAt, state.RetainDays))
        {
            return
            [
                new(
                    sha,
                    HistoryMismatchKind.Compaction,
                    HistoryPaths.State,
                    $"{HistoryPaths.State}, compactedAt {ReplayDifferences.Time(state.CompactedAt)} with retainDays {state.RetainDays.ToString(CultureInfo.InvariantCulture)} can't be replayed"),
            ];
        }

        _compactions++;
        var options = new HistoryOptions { Producer = state.Producer, Window = state.Window, RetainDays = state.RetainDays };
        bool otherMinor = _blobs.StateVersion(stateBlob) != HistoryJson.CurrentVersion;

        Replay fromParent = await ReplayAsync(parent, parent, options, state.CompactedAt).ConfigureAwait(false);
        if (await MatchesAsync(fromParent, tree, state.Window, otherMinor).ConfigureAwait(false))
            return [];

        // §4.3 step 5: the plan may have been made on an earlier commit and rebuilt on a newer tip.
        StatsState? parentState = parent.TryGetValue(HistoryPaths.State, out string? parentStateBlob)
            ? (await _blobs.StateAsync(parentStateBlob).ConfigureAwait(false)).Value
            : null;
        foreach (int candidate in await CandidatesAsync(parent, parentState, state.CompactedAt, state.RetainDays).ConfigureAwait(false))
        {
            IReadOnlyDictionary<string, string> source = await TreeAsync(_chain[candidate].Sha).ConfigureAwait(false);
            Replay replay = await ReplayAsync(source, parent, options, state.CompactedAt).ConfigureAwait(false);
            if (await MatchesAsync(replay, tree, state.Window, otherMinor).ConfigureAwait(false))
            {
                _rebuilt++;
                return [];
            }
        }

        var differences = new ReplayDifferences(_blobs, sha, state.Window);
        return await differences.DescribeAsync(fromParent, parent, tree).ConfigureAwait(false);
    }

    /// <summary>Plans a compaction on <paramref name="source"/>'s files and applies it to <paramref name="target"/>'s tree.</summary>
    private async Task<Replay> ReplayAsync(
        IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> target, HistoryOptions options, DateTimeOffset now)
    {
        HistoryRead<HistoryMeta>? meta = source.TryGetValue(HistoryPaths.Meta, out string? metaBlob)
            ? await _blobs.MetaAsync(metaBlob).ConfigureAwait(false)
            : null;
        HistoryRead<StatsState>? state = source.TryGetValue(HistoryPaths.State, out string? stateBlob)
            ? await _blobs.StateAsync(stateBlob).ConfigureAwait(false)
            : null;

        IReadOnlyDictionary<string, HistoryRead<StatsShard>> shards = new Dictionary<string, HistoryRead<StatsShard>>();
        IReadOnlyDictionary<string, HistoryRead<RunFile>> runs = new Dictionary<string, HistoryRead<RunFile>>();
        IReadOnlyDictionary<string, HistoryRead<ChangeFile>> changeFiles = new Dictionary<string, HistoryRead<ChangeFile>>();
        if (meta is not { IsValid: false } && state is not { IsValid: false })
        {
            // As HistoryCompaction.PlanAsync: shards with the stored window, the pending runs, every change file.
            int window = state?.Value?.Window ?? options.Window;
            var folded = new HashSet<string>(state?.Value?.Folded.Select(f => f.Path) ?? [], StringComparer.Ordinal);
            shards = await _blobs.ShardsAsync(Files(source, HistoryFiles.IsShard), window).ConfigureAwait(false);
            runs = await _blobs.RunsAsync(Files(source, p => HistoryFiles.IsRun(p) && !folded.Contains(p))).ConfigureAwait(false);
            changeFiles = await _blobs.ChangesAsync(Files(source, IsChange)).ConfigureAwait(false);
        }

        CompactionPlan plan;
        try
        {
            plan = HistoryCompaction.Plan(meta, state, shards, runs, changeFiles, options, now);
        }
        catch (OverflowException)
        {
            // Forged counts can sum past what state.changeTotals holds; no compaction could have written it.
            return Replay.Failed(HistoryPaths.State, "the replay's change totals overflow");
        }

        if (plan.Refused)
            return Replay.Failed(null, "the replay is refused: " + string.Join(" ", plan.Diagnostics.Select(d => d.Message)));
        if (plan.IsEmpty)
            return Replay.Failed(null, "the replay has nothing to fold or prune");

        IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes;
        try
        {
            changes = plan.Changes(_maxFileBytes);
        }
        catch (HistoryWriteException ex)
        {
            string? path = ex.Message.Split(':', 2)[0];
            return Replay.Failed(HistoryPaths.IsHistoryPath(path) ? path : null, "the replay can't write " + ex.Message.TrimEnd('.'));
        }

        var expected = new Dictionary<string, string>(target, StringComparer.Ordinal);
        foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in changes)
        {
            if (change.Value is { } content)
                expected[change.Key] = HistoryBlobId.Compute(content.Span, _log.ObjectFormat);
            else
                expected.Remove(change.Key);
        }

        return new Replay(expected, changes, null, null);
    }

    private async Task<bool> MatchesAsync(Replay replay, IReadOnlyDictionary<string, string> tree, int window, bool otherMinor)
    {
        if (replay.Expected is null)
            return false;

        List<string> differing = TreeDiff.Differing(replay.Expected, tree);
        if (differing.Count > 0 && !(otherMinor && await SameModelsAsync(differing, replay, tree, window).ConfigureAwait(false)))
            return false;

        // Seed the cache with the replay's own output: it equals the stored files, which are then never read.
        foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in replay.Changes!)
        {
            if (change.Value is not { } content || !replay.Expected.TryGetValue(change.Key, out string? blob))
                continue;
            if (change.Key == HistoryPaths.State && _blobs.Cached<StatsState>(blob) is null)
                _blobs.Seed(blob, HistoryJson.ReadState(content, change.Key));
            else if (HistoryFiles.IsShard(change.Key))
                _blobs.Seed(blob, HistoryJson.ReadShard(content, change.Key, int.MaxValue));
        }

        return true;
    }

    /// <summary>
    /// §4.3 step 4, other minors: stats files whose bytes differ are compared as this CLI's models.
    /// Fold markers have no model and must match by blob ID.
    /// </summary>
    private async Task<bool> SameModelsAsync(List<string> differing, Replay replay, IReadOnlyDictionary<string, string> tree, int window)
    {
        foreach (string path in differing)
        {
            bool modelled = path == HistoryPaths.State || HistoryFiles.IsShard(path);
            if (!modelled || !tree.TryGetValue(path, out string? blob) || replay.Changes!.GetValueOrDefault(path) is not { } replayed)
                return false;

            // TODO(spec 084): leave a newer minor's properties out of the replay's side once a minor adds any;
            // 1.0 is the only one, so the canonical form of the stored model is the comparison.
            byte[]? stored;
            try
            {
                if (path == HistoryPaths.State)
                {
                    HistoryRead<StatsState> read = await _blobs.StateAsync(blob).ConfigureAwait(false);
                    stored = read.IsValid ? HistoryJson.Write(read.Value) : null;
                }
                else
                {
                    HistoryRead<StatsShard> read = (await _blobs.ShardsAsync([(path, blob)], window).ConfigureAwait(false))[path];
                    stored = read.IsValid ? HistoryJson.Write(read.Value, window) : null;
                }
            }
            catch (HistoryWriteException)
            {
                stored = null;
            }

            if (stored is null || !replayed.Span.SequenceEqual(stored))
                return false;
        }

        return true;
    }

    /// <summary>Whether <see cref="HistoryCompaction.Plan"/> can subtract its settle time and retention from <paramref name="compactedAt"/>.</summary>
    private static bool Plannable(DateTimeOffset compactedAt, int retainDays)
    {
        // As the plan, from the time truncated to whole milliseconds.
        DateTimeOffset now = DateTimeOffset.FromUnixTimeMilliseconds(compactedAt.ToUnixTimeMilliseconds());
        TimeSpan sinceMin = now.UtcDateTime - DateTime.MinValue;
        return sinceMin >= HistoryCompaction.SettleTime && sinceMin.TotalDays >= retainDays;
    }

    /// <summary>
    /// §4.3 step 5: the parents of appends since the last stats change that added a run the plan from
    /// the parent folds, drops or reads aliases from, or a change file it folds; newest first.
    /// </summary>
    private async Task<List<int>> CandidatesAsync(
        IReadOnlyDictionary<string, string> parent, StatsState? parentState, DateTimeOffset compactedAt, int retainDays)
    {
        DateTimeOffset settled = compactedAt - HistoryCompaction.SettleTime;
        DateTimeOffset cutoff = compactedAt.AddDays(-retainDays);
        List<int> candidates = [];
        for (int k = _sinceStats.Count - 1; k >= 0; k--)
        {
            SinceStats seen = _sinceStats[k];
            if (!seen.IsAppend || seen.Index == 0)
                break;

            List<(string Path, string Blob)> added = [.. seen.Added.Where(parent.ContainsKey).Select(p => (p, parent[p]))];
            if (added.Count == 0)
                continue;

            Dictionary<string, HistoryRead<RunFile>> runs = await _blobs.RunsAsync([.. added.Where(a => !IsChange(a.Path))]).ConfigureAwait(false);
            Dictionary<string, HistoryRead<ChangeFile>> changes = await _blobs.ChangesAsync([.. added.Where(a => IsChange(a.Path))]).ConfigureAwait(false);
            bool changesPlan = runs.Values.Any(r => r.IsValid
                    && (r.Value.Run.StartedAt <= settled
                        || r.Value.Run.StartedAt < parentState?.PrunedBefore
                        || r.Value.Aliases.Count > 0))

                // A change file the plan from the parent folds (Spec 083 §5.4).
                || changes.Values.Any(c => c.IsValid && c.Value.RecordedAt < cutoff);
            if (changesPlan)
                candidates.Add(seen.Index - 1);
        }

        return candidates;
    }

    /// <summary>The latest good commit whose rollback tree, seen from this commit, is its tree; -1 when none.</summary>
    private async Task<int> RollbackTargetAsync(int index, IReadOnlyDictionary<string, string> tree)
    {
        if (!_goodByHead.TryGetValue(HeadKey(tree), out int target))
            return -1;

        IReadOnlyDictionary<string, string> expected = await RollbackTreeAsync(target, index).ConfigureAwait(false);
        return TreeDiff.Differing(expected, tree).Count == 0 ? target : -1;
    }

    /// <summary>
    /// §4.5: <c>meta.json</c> and <c>stats/</c> as at the target; its valid run and change files; and
    /// the first add after it, before <paramref name="before"/>, of every other valid one.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> RollbackTreeAsync(int target, int before)
    {
        // While a mismatch is unresolved every commit tries the same target, so its tree is listed once.
        if (_target?.Index != target)
            _target = (target, await TreeAsync(_chain[target].Sha).ConfigureAwait(false));
        IReadOnlyDictionary<string, string> at = _target.Value.Tree;
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        List<(string Path, string Blob)> files = [];
        foreach (KeyValuePair<string, string> file in at)
        {
            if (IsRunOrChange(file.Key))
                files.Add((file.Key, file.Value));
            else
                expected[file.Key] = file.Value;
        }

        foreach (KeyValuePair<string, List<(int Index, string Blob)>> adds in _adds)
        {
            if (at.ContainsKey(adds.Key))
                continue;
            foreach ((int index, string blob) in adds.Value)
            {
                if (index > target && index < before)
                {
                    files.Add((adds.Key, blob));
                    break;
                }
            }
        }

        IReadOnlySet<string> valid = await _blobs.ValidAsync(files).ConfigureAwait(false);
        foreach ((string path, string blob) in files.Where(f => valid.Contains(f.Path)))
            expected[path] = blob;
        return expected;
    }

    /// <summary>§4.4: every history file at the verified commit is valid.</summary>
    private async Task<List<HistoryMismatch>> CheckFilesAsync(IReadOnlyDictionary<string, string> tree)
    {
        List<(string Path, string Reason)> invalid = [];
        if (tree.TryGetValue(HistoryPaths.Meta, out string? metaBlob)
            && await _blobs.MetaAsync(metaBlob).ConfigureAwait(false) is { IsValid: false } meta)
        {
            invalid.Add((HistoryPaths.Meta, meta.Reason!));
        }

        int window = int.MaxValue;
        if (tree.TryGetValue(HistoryPaths.State, out string? stateBlob))
        {
            HistoryRead<StatsState> state = await _blobs.StateAsync(stateBlob).ConfigureAwait(false);
            if (state.IsValid)
                window = state.Value.Window;
            else
                invalid.Add((HistoryPaths.State, state.Reason!));
        }

        List<(string Path, string Blob)> shards = Files(tree, HistoryFiles.IsShard);
        foreach (KeyValuePair<string, HistoryRead<StatsShard>> shard in await _blobs.ShardsAsync(shards, window).ConfigureAwait(false))
        {
            if (!shard.Value.IsValid)
                invalid.Add((shard.Key, shard.Value.Reason!));
        }

        // Fold markers are judged by the replay; anything else under stats/ is no history file.
        foreach (string path in tree.Keys.Where(p => IsStats(p) && p != HistoryPaths.State && !HistoryFiles.IsShard(p)
            && !p.StartsWith(HistoryPaths.Folded, StringComparison.Ordinal)))
        {
            invalid.Add((path, "it is not a history file"));
        }

        List<(string Path, string Blob)> files = Files(tree, IsRunOrChange);
        IReadOnlySet<string> valid = await _blobs.ValidAsync(files).ConfigureAwait(false);
        List<(string Path, string Blob)> runs = [.. files.Where(f => !valid.Contains(f.Path) && HistoryFiles.IsRun(f.Path))];
        Dictionary<string, HistoryRead<RunFile>> reads = await _blobs.RunsAsync(runs).ConfigureAwait(false);
        Dictionary<string, HistoryRead<ChangeFile>> changeReads =
            await _blobs.ChangesAsync([.. files.Where(f => !valid.Contains(f.Path) && IsChange(f.Path))]).ConfigureAwait(false);
        foreach ((string path, _) in files.Where(f => !valid.Contains(f.Path)))
        {
            string reason = reads.TryGetValue(path, out HistoryRead<RunFile>? read) ? read.Reason!
                : changeReads.TryGetValue(path, out HistoryRead<ChangeFile>? change) ? change.Reason!
                : "it is not named as a run file";
            invalid.Add((path, reason));
        }

        return
        [
            .. invalid
                .OrderBy(i => i.Path, StringComparer.Ordinal)
                .Select(i => new HistoryMismatch(null, HistoryMismatchKind.Invalid, i.Path, $"{i.Path} is invalid: {i.Reason}")),
        ];
    }

    private void Retain(IReadOnlyDictionary<string, string> tree)
    {
        // Folded runs are never read again: their validity is kept apart.
        StatsState? state = tree.TryGetValue(HistoryPaths.State, out string? stateBlob) ? _blobs.Cached<StatsState>(stateBlob)?.Value : null;
        var folded = new HashSet<string>(state?.Folded.Select(f => f.Path) ?? [], StringComparer.Ordinal);
        var keep = new HashSet<string>(tree.Where(f => !folded.Contains(f.Key)).Select(f => f.Value), StringComparer.Ordinal);
        _blobs.Retain(keep);
    }

    private async Task<IReadOnlyDictionary<string, string>> TreeAsync(string sha)
    {
        IReadOnlyDictionary<string, string> tree = await _log.TreeAsync(sha, _cancellationToken).ConfigureAwait(false);
        return tree.Keys.All(HistoryPaths.IsHistoryPath)
            ? tree
            : tree.Where(f => HistoryPaths.IsHistoryPath(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
    }

    /// <summary>The blob IDs of <c>meta.json</c> and everything under <c>stats/</c>, as one key.</summary>
    private static string HeadKey(IReadOnlyDictionary<string, string> tree)
    {
        var text = new StringBuilder();
        foreach (KeyValuePair<string, string> file in tree.Where(f => !IsRunOrChange(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal))
            text.Append(file.Key).Append('\0').Append(file.Value).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static List<(string Path, string Blob)> Files(IReadOnlyDictionary<string, string> tree, Func<string, bool> filter) =>
        [.. tree.Where(f => filter(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => (f.Key, f.Value))];

    private static bool IsRunOrChange(string path) =>
        path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal) || path.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal);

    private static bool IsChange(string path) => path.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal);

    private static bool IsStats(string path) => path.StartsWith(HistoryPaths.Stats, StringComparison.Ordinal);

    private sealed record SinceStats(int Index, bool IsAppend, IReadOnlyList<string> Added);
}

/// <summary>A compaction replayed on a tree: the tree it must give, or why there is none.</summary>
/// <param name="Expected">The tree the compaction must have; null when the replay failed.</param>
/// <param name="Changes">The plan's changes; null when the replay failed.</param>
/// <param name="FailurePath">The file a failed replay is about, when there is one.</param>
/// <param name="Failure">Why the replay failed.</param>
internal sealed record Replay(
    IReadOnlyDictionary<string, string>? Expected,
    IReadOnlyDictionary<string, ReadOnlyMemory<byte>?>? Changes,
    string? FailurePath,
    string? Failure)
{
    public static Replay Failed(string? path, string failure) => new(null, null, path, failure);
}

/// <summary>What changed between two trees, each list ordinal.</summary>
internal sealed record TreeDiff(IReadOnlyList<string> Added, IReadOnlyList<string> Changed, IReadOnlyList<string> Deleted)
{
    public bool IsEmpty => Added.Count == 0 && Changed.Count == 0 && Deleted.Count == 0;

    public IEnumerable<string> All => Added.Concat(Changed).Concat(Deleted);

    public bool Touches(string path) => All.Contains(path, StringComparer.Ordinal);

    public static TreeDiff Of(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after) => new(
        [.. after.Keys.Where(p => !before.ContainsKey(p)).Order(StringComparer.Ordinal)],
        [.. after.Where(f => before.TryGetValue(f.Key, out string? b) && b != f.Value).Select(f => f.Key).Order(StringComparer.Ordinal)],
        [.. before.Keys.Where(p => !after.ContainsKey(p)).Order(StringComparer.Ordinal)]);

    /// <summary>The paths where two trees differ, ordinal.</summary>
    public static List<string> Differing(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        [.. a.Keys.Union(b.Keys, StringComparer.Ordinal).Where(p => a.GetValueOrDefault(p) != b.GetValueOrDefault(p)).Order(StringComparer.Ordinal)];
}
