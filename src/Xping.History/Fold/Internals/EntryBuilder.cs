// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.History.Model;

namespace Xping.History.Fold.Internals;

/// <summary>A stats entry being folded (Spec 006 §7.2–§7.5). Mutable, so a walk doesn't copy windows.</summary>
internal sealed class EntryBuilder(string key, string environmentKey, string? target)
{
    public string Key { get; set; } = key;

    public string EnvironmentKey { get; } = environmentKey;

    public string? Target { get; } = target;

    public int Runs { get; private set; }

    public int FlakyRuns { get; private set; }

    public int FinalFailures { get; private set; }

    public int RunsSinceLastFailure { get; private set; }

    public DateTimeOffset FirstSeen { get; private set; }

    public DateTimeOffset? LastFailure { get; private set; }

    public List<WindowSample> Window { get; private set; } = [];

    /// <summary>The shard the entry was read from; null for a new entry.</summary>
    public string? Source { get; init; }

    public static EntryBuilder From(StatsEntry entry, string? source = null) => new(entry.Key, entry.EnvironmentKey, entry.Target)
    {
        Source = source,
        Runs = entry.Runs,
        FlakyRuns = entry.FlakyRuns,
        FinalFailures = entry.FinalFailures,
        RunsSinceLastFailure = entry.RunsSinceLastFailure,
        FirstSeen = entry.FirstSeen,
        LastFailure = entry.LastFailure,
        Window = [.. entry.Window],
    };

    public void Fold(WindowSample sample, int window)
    {
        sample = sample with { StartedAt = Times.Ms(sample.StartedAt) };
        DateTimeOffset t = sample.StartedAt;

        // In order: after the newest window sample (§7.3). A new entry has none.
        bool inOrder = Window.Count == 0 || SampleComparer.Instance.Compare(sample, Window[^1]) > 0;

        FirstSeen = Runs == 0 || t < FirstSeen ? t : FirstSeen;
        Runs = checked(Runs + 1);
        if (sample.Outcome == RunOutcome.Flaky)
            FlakyRuns++;
        else if (sample.Outcome == RunOutcome.Fail)
            FinalFailures++;

        Insert(sample, inOrder);
        Trim(window);

        bool failed = sample.Outcome != RunOutcome.Pass;
        if (inOrder)
        {
            if (failed)
            {
                LastFailure = t;
                RunsSinceLastFailure = 0;
            }
            else
            {
                RunsSinceLastFailure++;
            }

            return;
        }

        bool afterLastFailure = LastFailure is not { } last || t > last;
        if (!afterLastFailure)
            return;

        if (failed)
        {
            LastFailure = t;

            // Counts only what the window still holds: a failure older than the window gives the
            // window size, a lower bound (§7.3).
            RunsSinceLastFailure = Window.Count(w => SampleComparer.Instance.Compare(w, sample) > 0);
        }
        else
        {
            RunsSinceLastFailure++;
        }
    }

    public void Merge(EntryBuilder other, int window)
    {
        RunsSinceLastFailure = MergedRunsSinceLastFailure(this, other);
        Runs = checked(Runs + other.Runs);
        FlakyRuns = checked(FlakyRuns + other.FlakyRuns);
        FinalFailures = checked(FinalFailures + other.FinalFailures);
        FirstSeen = other.FirstSeen < FirstSeen ? other.FirstSeen : FirstSeen;
        LastFailure = Max(LastFailure, other.LastFailure);

        List<WindowSample> merged = [.. Window, .. other.Window];
        merged.Sort(SampleComparer.Instance);
        Window = merged;
        Trim(window);
    }

    /// <summary>Cuts the window to <paramref name="window"/>; true when it was longer.</summary>
    public bool Trim(int window)
    {
        if (Window.Count <= window)
            return false;

        Window.RemoveRange(0, Window.Count - window);
        return true;
    }

    public StatsEntry ToEntry() => new()
    {
        Key = Key,
        EnvironmentKey = EnvironmentKey,
        Target = Target,
        Runs = Runs,
        FlakyRuns = FlakyRuns,
        FinalFailures = FinalFailures,
        RunsSinceLastFailure = RunsSinceLastFailure,
        FirstSeen = FirstSeen,
        LastFailure = LastFailure,
        Window = [.. Window],
    };

    // §7.4.
    private static int MergedRunsSinceLastFailure(EntryBuilder a, EntryBuilder b)
    {
        if (a.LastFailure is null && b.LastFailure is null)
            return checked(a.Runs + b.Runs);

        (EntryBuilder x, EntryBuilder y) = b.LastFailure is { } lb && (a.LastFailure is not { } la || lb > la) ? (b, a) : (a, b);
        DateTimeOffset lastFailure = x.LastFailure!.Value;

        if (y.FirstSeen > lastFailure)
            return checked(x.RunsSinceLastFailure + y.Runs);
        if (y.Window.Count == 0 || y.Window[^1].StartedAt <= lastFailure)
            return x.RunsSinceLastFailure;

        // Some of Y's runs are after the last failure, some not: what the window shows, a lower bound.
        return checked(x.RunsSinceLastFailure + y.Window.Count(w => w.StartedAt > lastFailure));
    }

    private static DateTimeOffset? Max(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : a > b ? a : b;

    private void Insert(WindowSample sample, bool inOrder)
    {
        if (inOrder)
        {
            Window.Add(sample);
            return;
        }

        int index = Window.BinarySearch(sample, SampleComparer.Instance);
        Window.Insert(index < 0 ? ~index : index, sample);
    }
}
