// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Model;

namespace Xping.History.Fold.Internals;

/// <summary>
/// Spec 006 §7.6 steps 4 and 5, shared by compaction and the reader: loads the stored entries,
/// cutting their windows, then walks runs in run order, applying each alias at its first-seen run
/// and folding each test into its entry.
/// </summary>
internal sealed class FoldWalk
{
    private readonly int _window;
    private readonly Dictionary<(string Key, string EnvironmentKey, string? Target), EntryBuilder> _entries = [];
    private readonly Dictionary<string, HashSet<(string Key, string EnvironmentKey, string? Target)>> _byKey = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dirty = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RunPosition> _appliedByFrom = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _appliedTo = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<AliasCandidate>> _undecidedByRun = new(StringComparer.Ordinal);

    public FoldWalk(int window, AliasResolution aliases)
    {
        _window = window;

        // Applied stored pairs still redirect late runs that started before them (§8.2).
        foreach (AliasRecord stored in aliases.Stored.Where(a => a.Status == AliasStatus.Applied))
            AddApplied(stored.From, stored.To, new RunPosition(stored.FirstSeenAt, stored.FirstSeen));

        foreach (AliasCandidate candidate in aliases.Candidates.Where(c => c.Status is null))
        {
            if (!_undecidedByRun.TryGetValue(candidate.FirstSeen.Path, out List<AliasCandidate>? list))
                _undecidedByRun[candidate.FirstSeen.Path] = list = [];
            list.Add(candidate);
        }
    }

    /// <summary>The entries, in no promised order.</summary>
    public IEnumerable<EntryBuilder> Entries => _entries.Values;

    /// <summary>The shards that must be rewritten: every one with a changed, added or removed entry.</summary>
    public IReadOnlySet<string> Dirty => _dirty;

    /// <summary>Loads a stored shard (§7.6 step 4: windows longer than the configured one are cut).</summary>
    public void Load(string path, StatsShard shard)
    {
        foreach (StatsEntry entry in shard.Entries)
        {
            var key = (entry.Key, entry.EnvironmentKey, entry.Target);
            string home = HistoryPaths.Shard(entry.Key);

            // A forged file can repeat an entry across shards or put one in the wrong shard: the first
            // read wins and both files are rewritten, so the history heals on the next compaction.
            if (_entries.ContainsKey(key) || !string.Equals(home, path, StringComparison.Ordinal))
            {
                _dirty.Add(path);
                _dirty.Add(home);
                if (_entries.ContainsKey(key))
                    continue;
            }

            EntryBuilder builder = EntryBuilder.From(entry, path);
            if (builder.Trim(_window))
                _dirty.Add(path);
            Add(builder);
        }
    }

    /// <summary>Folds runs, which must come in run order (§7.1).</summary>
    public void Walk(IEnumerable<PendingRun> runsInOrder)
    {
        foreach (PendingRun run in runsInOrder)
        {
            RunPosition position = run.Position;
            if (_undecidedByRun.TryGetValue(run.Path, out List<AliasCandidate>? aliases))
            {
                foreach (AliasCandidate alias in aliases)
                    Decide(alias, position);
            }

            string environmentKey = run.File.Environment.Key;
            foreach (RunTest test in run.File.Tests)
            {
                string key = test.Key;

                // A run under the old key that started before the alias belongs to the fingerprinted
                // test (IdentityAlias.Covers), even when it is folded after the merge.
                if (_appliedByFrom.TryGetValue(key, out RunPosition firstSeen) && position < firstSeen)
                    key = _appliedTo[key];

                EntryBuilder entry = Get(key, environmentKey, test.Target);
                entry.Fold(HistoryFold.Sample(run.File.Run, test), _window);
                Touch(entry);
            }
        }
    }

    private void Decide(AliasCandidate alias, RunPosition position)
    {
        DateTimeOffset startedAt = Times.Ms(position.StartedAt);
        EntryBuilder[] from = [.. EntriesOf(alias.From)];

        // Late: an entry under the old key, in any environment or target, already holds a sample from
        // this run's time or later, so merging would pull in runs of a new test that took the name.
        if (from.Any(e => e.Window.Count > 0 && e.Window[^1].StartedAt >= startedAt))
        {
            alias.Status = AliasStatus.Late;
            return;
        }

        alias.Status = AliasStatus.Applied;
        AddApplied(alias.From, alias.To, alias.FirstSeen);
        foreach (EntryBuilder source in from)
        {
            Remove(source);
            var toKey = (alias.To, source.EnvironmentKey, source.Target);
            if (_entries.TryGetValue(toKey, out EntryBuilder? into))
            {
                into.Merge(source, _window);
                Touch(into);
            }
            else
            {
                source.Key = alias.To;
                Add(source);
                Touch(source);
            }
        }
    }

    private void AddApplied(string from, string to, RunPosition firstSeen)
    {
        _appliedByFrom[from] = firstSeen;
        _appliedTo[from] = to;
    }

    private IEnumerable<EntryBuilder> EntriesOf(string key) =>
        _byKey.TryGetValue(key, out var keys) ? keys.Select(k => _entries[k]) : [];

    private EntryBuilder Get(string key, string environmentKey, string? target)
    {
        if (!_entries.TryGetValue((key, environmentKey, target), out EntryBuilder? entry))
        {
            entry = new EntryBuilder(key, environmentKey, target);
            Add(entry);
        }

        return entry;
    }

    private void Add(EntryBuilder entry)
    {
        var key = (entry.Key, entry.EnvironmentKey, entry.Target);
        _entries.Add(key, entry);
        if (!_byKey.TryGetValue(entry.Key, out var keys))
            _byKey[entry.Key] = keys = [];
        keys.Add(key);
    }

    private void Remove(EntryBuilder entry)
    {
        var key = (entry.Key, entry.EnvironmentKey, entry.Target);
        _entries.Remove(key);
        _byKey[entry.Key].Remove(key);
        Touch(entry);
    }

    private void Touch(EntryBuilder entry)
    {
        _dirty.Add(HistoryPaths.Shard(entry.Key));
        if (entry.Source is not null)
            _dirty.Add(entry.Source);
    }
}
