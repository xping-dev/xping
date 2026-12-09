// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Model;

namespace Xping.History.Serialization.Internals;

/// <summary>
/// The rules of Spec 006 §9.3 the schema can't say: they relate values to each other or to the
/// stored window. Each returns why the file is invalid, or null.
/// </summary>
internal static class HistoryInvariants
{
    public static string? Of(RunFile run) =>
        FirstDuplicate(run.Tests.Select(t => (t.Key, t.Target)), "tests", d => $"key '{d.Key}'{TargetText(d.Target)}");

    public static string? Of(StatsState state) =>
        FirstDuplicate(state.Folded.Select(f => f.Path), "folded", p => $"path '{p}'")
        ?? FirstDuplicate(state.Aliases.Select(a => (a.From, a.To)), "aliases", a => $"pair '{a.From}' → '{a.To}'")
        ?? (state.ChangeTotals is { } totals ? Of(totals) : null);

    /// <summary>Spec 083 §5.3: beyond the schema, the file is at the path its commit names.</summary>
    public static string? Of(ChangeFile change, string path)
    {
        string expected = HistoryPaths.Change(change.CommitSha);
        return path != expected
            ? $"its path is not {expected}, the one its commitSha names"
            : Of(change.Findings, "findings");
    }

    // Spec 083 §5.3: each rule once, each with something to count. Not in the schema: an anyOf
    // there would name a passing branch's error instead of the real one.
    private static string? Of(IReadOnlyList<ChangeFindingCount> findings, string list)
    {
        for (int i = 0; i < findings.Count; i++)
        {
            if (findings[i].Count == 0 && findings[i].Suppressed == 0)
                return $"/{list}/{i}: count and suppressed are both 0";
        }

        return FirstDuplicate(findings.Select(f => f.RuleId), list, r => $"ruleId '{r}'");
    }

    // Spec 083 §6.
    private static string? Of(ChangeTotals totals)
    {
        if (totals.WithFindings > totals.Analyzed)
            return $"/changeTotals: withFindings ({totals.WithFindings}) exceeds analyzed ({totals.Analyzed})";
        if (totals.FirstRecordedAt > totals.LastRecordedAt)
            return "/changeTotals: firstRecordedAt is after lastRecordedAt";
        return Of(totals.Findings, "changeTotals/findings");
    }

    /// <param name="shard">The shard.</param>
    /// <param name="window">The stored window, <c>state.window</c>: never the configured one.</param>
    public static string? Of(StatsShard shard, int window)
    {
        for (int i = 0; i < shard.Entries.Count; i++)
        {
            StatsEntry entry = shard.Entries[i];
            string where = $"/entries/{i}";

            if (entry.FlakyRuns + (long)entry.FinalFailures > entry.Runs)
                return $"{where}: flakyRuns + finalFailures ({entry.FlakyRuns} + {entry.FinalFailures}) exceeds runs ({entry.Runs})";
            if (entry.RunsSinceLastFailure > entry.Runs)
                return $"{where}: runsSinceLastFailure ({entry.RunsSinceLastFailure}) exceeds runs ({entry.Runs})";
            if (entry.Window.Count > Math.Min(entry.Runs, window))
                return $"{where}: the window has {entry.Window.Count} samples, over min(runs, state window) = {Math.Min(entry.Runs, window)}";
        }

        return FirstDuplicate(
            shard.Entries.Select(e => (e.Key, e.EnvironmentKey, e.Target)),
            "entries",
            d => $"key '{d.Key}' in environment '{d.EnvironmentKey}'{TargetText(d.Target)}");
    }

    private static string TargetText(string? target) => target is null ? string.Empty : $" for target '{target}'";

    // Tuples of strings compare ordinal by default.
    private static string? FirstDuplicate<T>(IEnumerable<T> items, string list, Func<T, string> describe)
    {
        var seen = new HashSet<T>();
        foreach (T item in items)
        {
            if (!seen.Add(item))
                return $"/{list}: {describe(item)} appears twice";
        }

        return null;
    }
}
