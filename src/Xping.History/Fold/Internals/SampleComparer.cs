// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.History.Serialization.Internals;

namespace Xping.History.Fold.Internals;

/// <summary>The sample order of Spec 006 §7.1.</summary>
internal sealed class SampleComparer : IComparer<WindowSample>
{
    public static readonly SampleComparer Instance = new();

    public int Compare(WindowSample? x, WindowSample? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return -1;
        if (y is null)
            return 1;

        // Milliseconds, as the window stores them.
        int c = x.StartedAt.ToUnixTimeMilliseconds().CompareTo(y.StartedAt.ToUnixTimeMilliseconds());
        if (c != 0)
            return c;

        c = Rank(x.Outcome).CompareTo(Rank(y.Outcome));
        if (c != 0)
            return c;

        c = Nullable.Compare(x.DurationMs, y.DurationMs);
        if (c != 0)
            return c;

        c = x.Attempts.CompareTo(y.Attempts);
        if (c != 0)
            return c;

        return (x.Signature, y.Signature) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,

            // site and exceptionType aren't in the hash, so the whole object decides.
            ({ } a, { } b) => string.CompareOrdinal(HistoryWriter.Signature(a), HistoryWriter.Signature(b)),
        };
    }

    private static int Rank(RunOutcome outcome) => outcome switch
    {
        RunOutcome.Pass => 0,
        RunOutcome.Flaky => 1,
        _ => 2,
    };
}

/// <summary>Times as history stores them.</summary>
internal static class Times
{
    /// <summary>Cut to whole milliseconds, UTC: what a file holds, so in-memory and read values compare alike.</summary>
    public static DateTimeOffset Ms(DateTimeOffset value) =>
        DateTimeOffset.FromUnixTimeMilliseconds(value.ToUnixTimeMilliseconds());
}

/// <summary>A run's place in run order (Spec 006 §7.1): start time, then path.</summary>
/// <param name="StartedAt">The run's <c>startedAt</c>.</param>
/// <param name="Path">The run file's path.</param>
internal readonly record struct RunPosition(DateTimeOffset StartedAt, string Path) : IComparable<RunPosition>
{
    public int CompareTo(RunPosition other)
    {
        int c = Times.Ms(StartedAt).CompareTo(Times.Ms(other.StartedAt));
        return c != 0 ? c : string.CompareOrdinal(Path, other.Path);
    }

    public static bool operator <(RunPosition left, RunPosition right) => left.CompareTo(right) < 0;

    public static bool operator >(RunPosition left, RunPosition right) => left.CompareTo(right) > 0;

    public static bool operator <=(RunPosition left, RunPosition right) => left.CompareTo(right) <= 0;

    public static bool operator >=(RunPosition left, RunPosition right) => left.CompareTo(right) >= 0;
}

/// <summary>A run file read and not yet folded.</summary>
/// <param name="Path">Its path.</param>
/// <param name="File">Its content.</param>
internal sealed record PendingRun(string Path, RunFile File)
{
    public RunPosition Position => new(File.Run.StartedAt, Path);
}
