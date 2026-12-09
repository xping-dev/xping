// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.History.Fold.Internals;
using Xping.History.Model;
using Xping.History.Serialization;

namespace Xping.History.Verification.Internals;

/// <summary>
/// Describes how a compaction differs from its replay (Spec 084 §7.2): one mismatch per differing
/// path; for a shard the first differing entry and field, for <c>state.json</c> the first differing
/// property. Stored files are read only here, to describe a mismatch.
/// </summary>
internal sealed class ReplayDifferences(ParsedBlobs blobs, string sha, int window)
{
    public static string Time(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) ?? "none";

    public async Task<List<HistoryMismatch>> DescribeAsync(
        Replay replay, IReadOnlyDictionary<string, string> parent, IReadOnlyDictionary<string, string> tree)
    {
        if (replay.Expected is null)
            return [new HistoryMismatch(sha, HistoryMismatchKind.Compaction, replay.FailurePath, replay.Failure!)];

        List<HistoryMismatch> found = [];
        foreach (string path in TreeDiff.Differing(replay.Expected, tree))
        {
            string what = await WhatAsync(path, replay, parent, tree).ConfigureAwait(false);
            found.Add(new HistoryMismatch(sha, HistoryMismatchKind.Compaction, path, $"{path}, {what}"));
        }

        return found;
    }

    private async Task<string> WhatAsync(
        string path, Replay replay, IReadOnlyDictionary<string, string> parent, IReadOnlyDictionary<string, string> tree)
    {
        bool inParent = parent.ContainsKey(path);
        if (!tree.TryGetValue(path, out string? blob))
            return inParent ? "deleted, but the replay keeps it" : "missing; the replay writes it";
        if (!replay.Expected!.ContainsKey(path))
            return inParent ? "kept, but the replay deletes it" : "added; the replay doesn't write it";
        if (replay.Changes!.GetValueOrDefault(path) is not { } replayed)
            return "changed; the replay leaves it as it was";

        if (path == HistoryPaths.State)
            return await StateAsync(blob, replayed).ConfigureAwait(false);
        if (HistoryFiles.IsShard(path))
            return await ShardAsync(path, blob, replayed).ConfigureAwait(false);
        return path.StartsWith(HistoryPaths.Folded, StringComparison.Ordinal)
            ? "is not the empty fold marker the replay writes"
            : "differs from the replay";
    }

    private async Task<string> StateAsync(string blob, ReadOnlyMemory<byte> replayed)
    {
        StatsState stored = (await blobs.StateAsync(blob).ConfigureAwait(false)).Value!;
        StatsState replay = HistoryJson.ReadState(replayed, HistoryPaths.State).Value!;

        if (stored.Producer != replay.Producer)
            return $"producer {stored.Producer.Name} {stored.Producer.Version}, replay {replay.Producer.Name} {replay.Producer.Version}";
        if (stored.PrunedBefore != replay.PrunedBefore)
            return $"prunedBefore {Time(stored.PrunedBefore)}, replay {Time(replay.PrunedBefore)}";
        if (stored.PrunedRuns != replay.PrunedRuns)
            return string.Create(CultureInfo.InvariantCulture, $"prunedRuns {stored.PrunedRuns}, replay {replay.PrunedRuns}");
        if (Totals(stored.ChangeTotals) != Totals(replay.ChangeTotals))
            return $"changeTotals {Totals(stored.ChangeTotals)}, replay {Totals(replay.ChangeTotals)}";
        if (!stored.Folded.SequenceEqual(replay.Folded))
            return List("folded", stored.Folded.Select(f => f.Path).ToList(), replay.Folded.Select(f => f.Path).ToList(), "runs");
        if (!stored.Aliases.SequenceEqual(replay.Aliases))
        {
            return List(
                "aliases",
                stored.Aliases.Select(a => $"{a.From} → {a.To} ({a.Status})").ToList(),
                replay.Aliases.Select(a => $"{a.From} → {a.To} ({a.Status})").ToList(),
                "pairs");
        }

        return "differs from the replay";
    }

    private static string Totals(ChangeTotals? totals) =>
        totals is null
            ? "none"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{totals.Analyzed} analyzed, {totals.WithFindings} with findings, {Time(totals.FirstRecordedAt)} to {Time(totals.LastRecordedAt)}{string.Concat(totals.Findings.OrderBy(f => f.RuleId, StringComparer.Ordinal).Select(f => string.Create(CultureInfo.InvariantCulture, $", {f.RuleId} {f.Count}/{f.Suppressed}")))}");

    private static string List(string name, List<string> stored, List<string> replay, string unit)
    {
        if (stored.Count != replay.Count)
            return $"{name} has {Count(stored.Count)} {unit}, replay {Count(replay.Count)}";

        // The compared text leaves some fields out: when it is equal, no item can be named.
        int i = Enumerable.Range(0, stored.Count).FirstOrDefault(i => stored[i] != replay[i], -1);
        return i < 0 ? "differs from the replay" : $"{name} has {stored[i]}, replay {replay[i]}";
    }

    private async Task<string> ShardAsync(string path, string blob, ReadOnlyMemory<byte> replayed)
    {
        HistoryRead<StatsShard> read = (await blobs.ShardsAsync([(path, blob)], window).ConfigureAwait(false))[path];
        if (!read.IsValid)
            return $"it is invalid: {read.Reason}";

        StatsShard replay = HistoryJson.ReadShard(replayed, path, int.MaxValue).Value!;
        Dictionary<(string, string, string), StatsEntry> stored = read.Value.Entries.ToDictionary(Key);
        Dictionary<(string, string, string), StatsEntry> replayEntries = replay.Entries.ToDictionary(Key);

        List<(string Key, string Environment, string Target)> differing =
        [
            .. stored.Keys.Union(replayEntries.Keys)
                .Where(k => !stored.TryGetValue(k, out StatsEntry? a) || !replayEntries.TryGetValue(k, out StatsEntry? b) || Text(a) != Text(b))
                .OrderBy(k => k.Item1, StringComparer.Ordinal)
                .ThenBy(k => k.Item2, StringComparer.Ordinal)
                .ThenBy(k => k.Item3, StringComparer.Ordinal),
        ];

        if (differing.Count == 0)
            return "differs from the replay";

        (string key, string environment, string target) = differing[0];
        string where = $"{key} on {environment}{(target.Length > 0 ? $" for {target}" : string.Empty)}";
        string entries = differing.Count == 1 ? "1 entry differs" : $"{Count(differing.Count)} entries differ";
        return $"{entries}; first {where}: {Field(stored.GetValueOrDefault(differing[0]), replayEntries.GetValueOrDefault(differing[0]))}";
    }

    private static string Field(StatsEntry? stored, StatsEntry? replay)
    {
        if (stored is null)
            return "missing, the replay has it";
        if (replay is null)
            return "not in the replay";
        if (stored.Runs != replay.Runs)
            return $"runs {Count(stored.Runs)}, replay {Count(replay.Runs)}";
        if (stored.FlakyRuns != replay.FlakyRuns)
            return $"flakyRuns {Count(stored.FlakyRuns)}, replay {Count(replay.FlakyRuns)}";
        if (stored.FinalFailures != replay.FinalFailures)
            return $"finalFailures {Count(stored.FinalFailures)}, replay {Count(replay.FinalFailures)}";
        if (stored.RunsSinceLastFailure != replay.RunsSinceLastFailure)
            return $"runsSinceLastFailure {Count(stored.RunsSinceLastFailure)}, replay {Count(replay.RunsSinceLastFailure)}";
        if (stored.FirstSeen != replay.FirstSeen)
            return $"firstSeen {Time(stored.FirstSeen)}, replay {Time(replay.FirstSeen)}";
        if (stored.LastFailure != replay.LastFailure)
            return $"lastFailure {Time(stored.LastFailure)}, replay {Time(replay.LastFailure)}";
        if (stored.Window.Count != replay.Window.Count)
            return $"window has {Count(stored.Window.Count)} samples, replay {Count(replay.Window.Count)}";

        // The compared text leaves some fields out: when it is equal, no sample can be named.
        int i = Enumerable.Range(0, stored.Window.Count).FirstOrDefault(i => Text(stored.Window[i]) != Text(replay.Window[i]), -1);
        return i < 0 ? "differs from the replay" : $"window sample {Count(i + 1)} differs";
    }

    private static (string, string, string) Key(StatsEntry entry) => (entry.Key, entry.EnvironmentKey, entry.Target ?? string.Empty);

    private static string Text(StatsEntry entry) =>
        System.Text.Encoding.UTF8.GetString(HistoryJson.Write(new StatsShard { Entries = [entry] }, int.MaxValue));

    private static string Text(WindowSample sample) =>
        sample.StartedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) + " " + sample.Outcome + " "
        + sample.DurationMs?.ToString("R", CultureInfo.InvariantCulture) + " " + sample.Attempts.ToString(CultureInfo.InvariantCulture)
        + " " + sample.Signature?.Hash;

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
