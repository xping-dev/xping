// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;

namespace Xping.History.Fold.Internals;

/// <summary>Finds and reads the files of Spec 006 §3 in a snapshot. Nothing else on the branch is read.</summary>
internal static partial class HistoryFiles
{
    public static bool IsRun(string path) =>
        path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal)
        && path.EndsWith(".json", StringComparison.Ordinal)
        && path.IndexOf('/', HistoryPaths.Runs.Length) < 0
        && path.Length > HistoryPaths.Runs.Length + ".json".Length;

    public static bool IsShard(string path) => ShardPattern().IsMatch(path);

    /// <summary>
    /// Every file under <c>changes/</c>, ordinal (Spec 083 §5.4). All are read: one not named by its
    /// commit is an invalid change file, reported and left in place, never ignored.
    /// </summary>
    public static IReadOnlyList<string> Changes(IHistorySnapshot snapshot) =>
        [.. snapshot.List(HistoryPaths.Changes).Order(StringComparer.Ordinal)];

    public static IReadOnlyList<string> Shards(IHistorySnapshot snapshot) =>
        [.. snapshot.List(HistoryPaths.Shards).Where(IsShard).Order(StringComparer.Ordinal)];

    /// <summary>Run files not in <c>state.folded</c>, ordinal.</summary>
    public static IReadOnlyList<string> Pending(IHistorySnapshot snapshot, StatsState? state)
    {
        var folded = new HashSet<string>(state?.Folded.Select(f => f.Path) ?? [], StringComparer.Ordinal);
        return [.. snapshot.List(HistoryPaths.Runs).Where(p => IsRun(p) && !folded.Contains(p)).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Run files without a fold marker, ordinal: the pending runs as the tree shows them (§6.4), known
    /// before <c>state.json</c> is read. Only a guess: <c>state.folded</c> decides.
    /// </summary>
    public static IReadOnlyList<string> Unmarked(IHistorySnapshot snapshot)
    {
        var markers = new HashSet<string>(snapshot.List(HistoryPaths.Folded), StringComparer.Ordinal);
        return [.. snapshot.List(HistoryPaths.Runs).Where(p => IsRun(p) && !markers.Contains(HistoryPaths.FoldMarker(p))).Order(StringComparer.Ordinal)];
    }

    /// <summary>The first batch (§9.1): <c>meta.json</c> and <c>state.json</c>, null when absent.</summary>
    public static async Task<(HistoryRead<HistoryMeta>? Meta, HistoryRead<StatsState>? State)> ReadHeadAsync(
        IHistorySnapshot snapshot, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> head =
            await snapshot.ReadManyAsync([HistoryPaths.Meta, HistoryPaths.State], cancellationToken).ConfigureAwait(false);
        return Head(head);
    }

    /// <summary><c>meta.json</c> and <c>state.json</c> from files already read, null when absent.</summary>
    public static (HistoryRead<HistoryMeta>? Meta, HistoryRead<StatsState>? State) Head(
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> head)
    {
        return (
            head.TryGetValue(HistoryPaths.Meta, out ReadOnlyMemory<byte> meta) ? HistoryJson.ReadMeta(meta, HistoryPaths.Meta) : null,
            head.TryGetValue(HistoryPaths.State, out ReadOnlyMemory<byte> state) ? HistoryJson.ReadState(state, HistoryPaths.State) : null);
    }

    [GeneratedRegex("^stats/tests/[0-9a-f]{2}\\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex ShardPattern();
}
