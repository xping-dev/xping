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
        ?? FirstDuplicate(state.Aliases.Select(a => (a.From, a.To)), "aliases", a => $"pair '{a.From}' → '{a.To}'");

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
