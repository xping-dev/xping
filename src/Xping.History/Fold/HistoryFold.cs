// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.History.Fold.Internals;
using Xping.History.Model;
using Xping.Session.Models.Executions;

namespace Xping.History.Fold;

/// <summary>
/// The fold that turns runs into stats (Spec 006 §7): pure functions, no IO, no clock. Compaction,
/// the reader and <c>history verify</c> all use them, so their numbers can't disagree.
/// </summary>
public static class HistoryFold
{
    /// <summary>
    /// The sample order (§7.1): time, then outcome (pass, flaky, fail), then duration (null first),
    /// then attempts, then signature (absent first, then its canonical JSON, ordinal). A total order
    /// on sample content, so a fold doesn't depend on which file was read first.
    /// </summary>
    public static IComparer<WindowSample> SampleOrder { get; } = SampleComparer.Instance;

    /// <summary>The window sample one test of one run gives (§6.3), with <c>t = run.startedAt</c>.</summary>
    /// <param name="run">The run.</param>
    /// <param name="test">One of its tests.</param>
    /// <returns>The sample.</returns>
    public static WindowSample Sample(RunInfo run, RunTest test)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(test);

        FailureSignature? signature = test.Outcome == RunOutcome.Pass
            ? null
            : test.Attempts
                .OrderBy(a => a.Origin)
                .ThenBy(a => a.Number)
                .FirstOrDefault(a => a.Outcome != AttemptOutcome.Pass)?.Signature;

        return new WindowSample(
            Times.Ms(run.StartedAt),
            test.Outcome,
            test.Outcome == RunOutcome.Fail ? null : test.DurationMs,

            // No attempts list means one passing initial attempt (§5.2 step 8).
            Math.Max(1, test.Attempts.Count),
            signature);
    }

    /// <summary>Starts an entry from one sample (§7.2).</summary>
    /// <param name="key">The identity key.</param>
    /// <param name="environmentKey">The environment key.</param>
    /// <param name="target">The target; null when none.</param>
    /// <param name="sample">The first sample.</param>
    /// <returns>The entry.</returns>
    public static StatsEntry Start(string key, string environmentKey, string? target, WindowSample sample)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(environmentKey);
        ArgumentNullException.ThrowIfNull(sample);

        var builder = new EntryBuilder(key, environmentKey, target);
        builder.Fold(sample, int.MaxValue);
        return builder.ToEntry();
    }

    /// <summary>Folds one sample into an entry (§7.2, §7.3).</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="sample">The sample, in order or late.</param>
    /// <param name="window">The window size, from 1.</param>
    /// <returns>The new entry.</returns>
    public static StatsEntry Fold(StatsEntry entry, WindowSample sample, int window)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentOutOfRangeException.ThrowIfLessThan(window, 1);

        EntryBuilder builder = EntryBuilder.From(entry);
        builder.Fold(sample, window);
        return builder.ToEntry();
    }

    /// <summary>
    /// Merges <paramref name="other"/> into <paramref name="entry"/> (§7.4), keeping
    /// <paramref name="entry"/>'s key, environment and target. Used by aliases.
    /// </summary>
    /// <param name="entry">The entry merged into.</param>
    /// <param name="other">The entry merged in.</param>
    /// <param name="window">The window size, from 1.</param>
    /// <returns>The merged entry.</returns>
    public static StatsEntry Merge(StatsEntry entry, StatsEntry other, int window)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(other);
        ArgumentOutOfRangeException.ThrowIfLessThan(window, 1);

        EntryBuilder builder = EntryBuilder.From(entry);
        builder.Merge(EntryBuilder.From(other), window);
        return builder.ToEntry();
    }

    /// <summary>Cuts an entry's window to the newest <paramref name="window"/> samples (§7.5).</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="window">The window size, from 1.</param>
    /// <returns>The entry, cut; the same instance when it already fits.</returns>
    public static StatsEntry Cut(StatsEntry entry, int window)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfLessThan(window, 1);

        return entry.Window.Count <= window ? entry : entry with { Window = [.. entry.Window.Skip(entry.Window.Count - window)] };
    }
}
