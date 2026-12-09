// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.History.Fold.Internals;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Session.Identity;

namespace Xping.History.Reading;

/// <summary>
/// The history as <c>check</c> sees it (Spec 006 §9.1): the stored entries with every pending run
/// folded in, by the same code as compaction, so a run counts as soon as <c>record</c> pushed it.
/// </summary>
public sealed class HistoryView
{
    private readonly Dictionary<(string Key, string EnvironmentKey, string? Target), StatsEntry> _byKey;

    private HistoryView(
        IReadOnlyList<StatsEntry> entries,
        IReadOnlyList<Diagnostic> diagnostics,
        StatsState? state = null,
        IReadOnlyList<string>? pendingRuns = null,
        int skippedFiles = 0,
        bool unusable = false)
    {
        Entries = entries;
        Diagnostics = diagnostics;
        State = state;
        PendingRuns = pendingRuns ?? [];
        SkippedFiles = skippedFiles;
        IsUnusable = unusable;
        _byKey = entries.ToDictionary(e => (e.Key, e.EnvironmentKey, e.Target));
    }

    /// <summary>No history.</summary>
    public static HistoryView Empty { get; } = new([], []);

    /// <summary><c>stats/state.json</c> as read; null when never compacted, or when the view is unusable.</summary>
    public StatsState? State { get; }

    /// <summary>
    /// The pending run files folded in memory (Spec 083 §4.4), ordinal: valid, not in
    /// <c>state.folded</c>, and not started before <c>prunedBefore</c>.
    /// </summary>
    public IReadOnlyList<string> PendingRuns { get; }

    /// <summary>The run files and shards skipped for bad content (<c>XPD013</c>) while loading.</summary>
    public int SkippedFiles { get; }

    /// <summary>The entries, by key, environment key, then target (null first), ordinal.</summary>
    public IReadOnlyList<StatsEntry> Entries { get; }

    /// <summary>
    /// The default-branch runs the baselines cover (Spec 007 §3.2 <c>inputs.history.runs</c>): the
    /// most runs any loaded entry holds; 0 without entries.
    /// </summary>
    public int Runs => Entries.Count == 0 ? 0 : Entries.Max(e => e.Runs);

    /// <summary>
    /// Whether the whole history was refused (a file of a newer major, an invalid head file): no
    /// entries, and the one diagnostic saying why. <c>check</c> reports it as <c>unreadable</c>.
    /// </summary>
    public bool IsUnusable { get; }

    /// <summary>
    /// <c>XPD013</c> for each invalid run file or shard skipped, or the one that made the history unusable;
    /// <c>XPD014</c> once when a file is of a newer major (then the view is empty). <c>check</c> goes on
    /// without what they name (§9.3). A valid pending run started before <c>prunedBefore</c> is skipped
    /// without a diagnostic (§10): it isn't invalid.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// Reads and folds a history (§9.1) in one batch; one more when the fold markers hid a pending run,
    /// and one more when a pending alias needs an FQN shard not requested.
    /// </summary>
    /// <param name="snapshot">The history.</param>
    /// <param name="options">The window and the keys to load.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The view. Never throws for bad content: an unusable history is an empty view with its diagnostic.</returns>
    public static async Task<HistoryView> LoadAsync(
        IHistorySnapshot snapshot, HistoryReadOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Window, 1);

        IReadOnlyList<string> shardPaths = HistoryFiles.Shards(snapshot);
        HashSet<string>? requested = options.DeclarationKeys is { } keys ? new(keys, StringComparer.Ordinal) : null;
        var existingShards = new HashSet<string>(shardPaths, StringComparer.Ordinal);
        List<string> wanted = requested is null
            ? [.. shardPaths]
            : [.. requested.Select(HistoryPaths.Shard).Where(existingShards.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        // One batch for everything the tree names (§9.1): the head, the shards, and the run files
        // without a fold marker, which are the pending runs whenever the markers match state.folded.
        IReadOnlyList<string> guessed = HistoryFiles.Unmarked(snapshot);
        var files = new Dictionary<string, ReadOnlyMemory<byte>>(
            await snapshot.ReadManyAsync([HistoryPaths.Meta, HistoryPaths.State, .. wanted, .. guessed], cancellationToken).ConfigureAwait(false),
            StringComparer.Ordinal);

        (HistoryRead<HistoryMeta>? meta, HistoryRead<StatsState>? stateRead) = HistoryFiles.Head(files);
        if (Newer(meta?.Diagnostic, stateRead?.Diagnostic) is { } newerHead)
            return Unusable(newerHead);
        if (meta is { IsValid: false })
            return Unusable(meta.Diagnostic!);
        if (stateRead is { IsValid: false })
            return Unusable(stateRead.Diagnostic!);

        StatsState? state = stateRead?.Value;
        if (state is null && shardPaths.Count > 0)
        {
            return Unusable(DiagnosticCodes.Create(
                DiagnosticCodes.HistoryFileInvalid,
                $"History file {HistoryPaths.State} is missing while shards exist, so no history is used.",
                HistoryPaths.State));
        }

        // state.folded decides. A pending run the markers hid (a marker without its folded entry: a
        // forged or hand-edited tree) costs one more batch; a guessed run that is folded is ignored.
        IReadOnlyList<string> runPaths = HistoryFiles.Pending(snapshot, state);
        var guessedSet = new HashSet<string>(guessed, StringComparer.Ordinal);
        string[] missed = [.. runPaths.Where(p => !guessedSet.Contains(p))];
        if (missed.Length > 0)
        {
            IReadOnlyDictionary<string, ReadOnlyMemory<byte>> more =
                await snapshot.ReadManyAsync(missed, cancellationToken).ConfigureAwait(false);
            foreach (KeyValuePair<string, ReadOnlyMemory<byte>> file in more)
                files[file.Key] = file.Value;
        }

        List<Diagnostic> diagnostics = [];
        List<PendingRun> pending = [];
        foreach (string path in runPaths)
        {
            if (!files.TryGetValue(path, out ReadOnlyMemory<byte> content))
                continue;

            HistoryRead<RunFile> run = HistoryJson.ReadRun(content, path);
            if (run.Status == HistoryReadStatus.NewerMajor)
                return Unusable(run.Diagnostic!);
            if (!run.IsValid)
                diagnostics.Add(run.Diagnostic!);

            // Skipped as compaction drops it (§10): its job may already be in the counters.
            else if (!(run.Value.Run.StartedAt < state?.PrunedBefore))
                pending.Add(new PendingRun(path, run.Value));
        }

        pending.Sort((a, b) => a.Position.CompareTo(b.Position));
        AliasResolution aliases = AliasResolution.Resolve(state?.Aliases ?? [], pending);

        // A pending alias into a requested key merges its FQN entries in, and decides lateness from
        // them: their shard is needed too. Rare, so a third batch rather than every alias shard always.
        Dictionary<string, ReadOnlyMemory<byte>> shardFiles = wanted
            .Where(files.ContainsKey)
            .ToDictionary(p => p, p => files[p], StringComparer.Ordinal);
        if (requested is not null)
        {
            string[] extra =
            [
                .. aliases.Candidates
                    .Where(c => c.Status is null && requested.Contains(IdentityKeys.DeclarationKey(c.To)))
                    .Select(c => HistoryPaths.Shard(c.From))
                    .Where(p => existingShards.Contains(p) && !shardFiles.ContainsKey(p))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ];

            if (extra.Length > 0)
            {
                IReadOnlyDictionary<string, ReadOnlyMemory<byte>> more =
                    await snapshot.ReadManyAsync(extra, cancellationToken).ConfigureAwait(false);
                foreach (KeyValuePair<string, ReadOnlyMemory<byte>> file in more)
                    shardFiles[file.Key] = file.Value;
            }
        }

        // The stored window, never the configured one, bounds what a shard may hold.
        int storedWindow = state?.Window ?? options.Window;
        var walk = new FoldWalk(options.Window, aliases);
        foreach (KeyValuePair<string, ReadOnlyMemory<byte>> file in shardFiles.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            HistoryRead<StatsShard> shard = HistoryJson.ReadShard(file.Value, file.Key, storedWindow);
            if (shard.Status == HistoryReadStatus.NewerMajor)
                return Unusable(shard.Diagnostic!);
            if (shard.IsValid)
                walk.Load(file.Key, shard.Value);
            else
                diagnostics.Add(shard.Diagnostic!);
        }

        walk.Walk(pending);

        StatsEntry[] entries =
        [
            .. walk.Entries
                .Where(e => requested is null || requested.Contains(IdentityKeys.DeclarationKey(e.Key)))
                .Select(e => e.ToEntry())
                .OrderBy(e => e.Key, StringComparer.Ordinal)
                .ThenBy(e => e.EnvironmentKey, StringComparer.Ordinal)
                .ThenBy(e => e.Target, StringComparer.Ordinal),
        ];

        return new HistoryView(
            entries,
            diagnostics,
            state,
            [.. pending.Select(r => r.Path).Order(StringComparer.Ordinal)],
            diagnostics.Count);
    }

    /// <summary>The entry of one key in one environment and target.</summary>
    /// <param name="testKey">The identity key.</param>
    /// <param name="environmentKey">The environment key.</param>
    /// <param name="target">The target; null when none.</param>
    /// <returns>The entry, or null when the view has none: not recorded, or not loaded.</returns>
    public StatsEntry? Find(string testKey, string environmentKey, string? target)
    {
        ArgumentNullException.ThrowIfNull(testKey);
        ArgumentNullException.ThrowIfNull(environmentKey);
        return _byKey.GetValueOrDefault((testKey, environmentKey, target));
    }

    private static Diagnostic? Newer(params Diagnostic?[] diagnostics) =>
        diagnostics.FirstOrDefault(d => d?.Code == DiagnosticCodes.HistoryVersionUnsupported);

    private static HistoryView Unusable(Diagnostic diagnostic) => new([], [diagnostic], unusable: true);
}
