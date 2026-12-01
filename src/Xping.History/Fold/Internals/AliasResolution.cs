// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Model;

namespace Xping.History.Fold.Internals;

/// <summary>
/// The aliases a fold considers (Spec 006 §8.2): the stored ones, with their status, plus the pairs
/// of every pending run. Superseded and ambiguous are decided here, over all of them, so the reader
/// and compaction agree whichever runs are eligible; late and applied are decided by the walk when it
/// reaches the first-seen run.
/// </summary>
internal sealed class AliasResolution
{
    private AliasResolution(IReadOnlyList<AliasRecord> stored, IReadOnlyList<AliasCandidate> candidates)
    {
        Stored = stored;
        Candidates = candidates;
    }

    /// <summary>The stored pairs. Their status never changes.</summary>
    public IReadOnlyList<AliasRecord> Stored { get; }

    /// <summary>The pairs first seen in pending runs, in run order of their first-seen run.</summary>
    public IReadOnlyList<AliasCandidate> Candidates { get; }

    /// <param name="stored"><c>state.aliases</c>.</param>
    /// <param name="pending">Every pending run, eligible or not, in run order.</param>
    public static AliasResolution Resolve(IReadOnlyList<AliasRecord> stored, IReadOnlyList<PendingRun> pending)
    {
        var storedPairs = new HashSet<(string From, string To)>(stored.Select(a => (a.From, a.To)));
        var candidates = new List<AliasCandidate>();
        var seen = new HashSet<(string From, string To)>();
        foreach (PendingRun run in pending)
        {
            // Repeats are harmless: only the first run, in run order, counts (§8.1).
            foreach (RunAlias alias in run.File.Aliases.OrderBy(a => a.From, StringComparer.Ordinal).ThenBy(a => a.To, StringComparer.Ordinal))
            {
                if (!storedPairs.Contains((alias.From, alias.To)) && seen.Add((alias.From, alias.To)))
                    candidates.Add(new AliasCandidate(alias.From, alias.To, run.Position));
            }
        }

        // Superseded (step 1): a pair on the same key first seen in an earlier run, or stored, whatever
        // that pair's own status. Stored pairs keep theirs even when the pending run is older.
        Dictionary<string, RunPosition?> earliestFrom = Earliest(stored, candidates, a => a.From, a => a.From);
        Dictionary<string, RunPosition?> earliestTo = Earliest(stored, candidates, a => a.To, a => a.To);
        foreach (AliasCandidate candidate in candidates)
        {
            if (Before(earliestFrom[candidate.From], candidate.FirstSeen) || Before(earliestTo[candidate.To], candidate.FirstSeen))
                candidate.Status = AliasStatus.Superseded;
        }

        // Ambiguous (step 2), among the rest only: a superseded pair makes no other ambiguous. Pairs
        // left on one key were all first seen in the same run, so two of them conflict.
        List<AliasCandidate> standing = [.. candidates.Where(c => c.Status is null)];
        HashSet<string> repeatedFrom = Repeated(standing.Select(c => c.From));
        HashSet<string> repeatedTo = Repeated(standing.Select(c => c.To));
        foreach (AliasCandidate candidate in standing)
        {
            if (repeatedFrom.Contains(candidate.From) || repeatedTo.Contains(candidate.To))
                candidate.Status = AliasStatus.Ambiguous;
        }

        return new AliasResolution(stored, candidates);
    }

    // A stored pair is earlier than any pending one: null stands for it.
    private static bool Before(RunPosition? earliest, RunPosition position) => earliest is not { } e || e < position;

    private static Dictionary<string, RunPosition?> Earliest(
        IReadOnlyList<AliasRecord> stored,
        List<AliasCandidate> candidates,
        Func<AliasRecord, string> storedSide,
        Func<AliasCandidate, string> side)
    {
        var earliest = new Dictionary<string, RunPosition?>(StringComparer.Ordinal);
        foreach (AliasRecord record in stored)
            earliest[storedSide(record)] = null;

        foreach (AliasCandidate candidate in candidates)
        {
            string key = side(candidate);
            if (!earliest.TryGetValue(key, out RunPosition? seen))
                earliest[key] = candidate.FirstSeen;
            else if (seen is { } s && candidate.FirstSeen < s)
                earliest[key] = candidate.FirstSeen;
        }

        return earliest;
    }

    // The pairs are distinct, so a key seen twice on one side maps to two keys on the other.
    private static HashSet<string> Repeated(IEnumerable<string> keys) =>
        [.. keys.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Skip(1).Any()).Select(g => g.Key)];
}

/// <summary>A pair first seen in a pending run.</summary>
/// <param name="From">The FQN key.</param>
/// <param name="To">The fingerprint key.</param>
/// <param name="FirstSeen">Its first-seen run.</param>
internal sealed record AliasCandidate(string From, string To, RunPosition FirstSeen)
{
    /// <summary>Null until decided: superseded and ambiguous up front, late and applied by the walk.</summary>
    public AliasStatus? Status { get; set; }

    public AliasRecord ToRecord() =>
        new(From, To, FirstSeen.Path, FirstSeen.StartedAt, Status ?? throw new InvalidOperationException("An alias is stored only once decided."));
}
