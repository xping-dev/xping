// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;

namespace Xping.Cli.Check;

/// <summary>
/// The stage times of one <c>check</c> (Spec 038 §7.1). Each stage is one entry with its total: a
/// stage that runs in pieces adds to its own entry, and <see cref="Stages"/> lists them in
/// <see cref="CheckStages.Order"/>, whatever order they ran in. A stage that never ran is left out.
/// </summary>
internal sealed class StageClock
{
    private readonly TimeProvider _time;
    private readonly DateTimeOffset _processStart;
    private readonly long _created;
    private readonly long _startupMs;
    private readonly Dictionary<string, long> _totals = new(StringComparer.Ordinal);

    /// <summary>Starts the clock and records <c>startup</c>: process start to now (§4.1).</summary>
    /// <param name="time">The clock.</param>
    /// <param name="processStart">When the process started; <c>timing.startedAt</c>.</param>
    public StageClock(TimeProvider time, DateTimeOffset processStart)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        _processStart = processStart;
        _created = time.GetTimestamp();

        // A clock that moved back (or a start time from another clock) is never a negative stage.
        _startupMs = Math.Max(0, (long)(time.GetUtcNow() - processStart).TotalMilliseconds);
        _totals[CheckStages.Startup] = _startupMs;
    }

    /// <summary>The stages that ran, in <see cref="CheckStages.Order"/>, each with its total.</summary>
    public IReadOnlyList<StageTiming> Stages =>
        [.. CheckStages.Order.Where(_totals.ContainsKey).Select(name => new StageTiming(name, _totals[name]))];

    /// <summary>Runs <paramref name="work"/> and adds its time to <paramref name="stage"/>, also when it throws.</summary>
    /// <typeparam name="T">What the work returns.</typeparam>
    /// <param name="stage">A name from <see cref="CheckStages"/>.</param>
    /// <param name="work">The work.</param>
    /// <returns>What the work returned.</returns>
    public T Run<T>(string stage, Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        long started = Start(stage);
        try
        {
            return work();
        }
        finally
        {
            AddSince(stage, started);
        }
    }

    /// <summary>Runs <paramref name="work"/> and adds its time to <paramref name="stage"/>, also when it throws.</summary>
    /// <typeparam name="T">What the work returns.</typeparam>
    /// <param name="stage">A name from <see cref="CheckStages"/>.</param>
    /// <param name="work">The work.</param>
    /// <returns>What the work returned.</returns>
    public async Task<T> RunAsync<T>(string stage, Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        long started = Start(stage);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            AddSince(stage, started);
        }
    }

    /// <summary>Adds a time measured elsewhere (<c>DiffAnalysis.Stages</c>, the evaluation's rules and policy).</summary>
    /// <param name="timing">The stage and its time.</param>
    /// <exception cref="ArgumentException">The name isn't one of <see cref="CheckStages.Order"/>.</exception>
    public void Add(StageTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        Require(timing.Name);
        _totals[timing.Name] = _totals.GetValueOrDefault(timing.Name) + Math.Max(0, timing.DurationMs);
    }

    /// <summary>A timestamp to pass to <see cref="AddSince"/>, for work whose stage is known only when it ends.</summary>
    /// <param name="stage">The stage it is expected to go to; checked now, so a typo fails before the work.</param>
    /// <returns>The timestamp.</returns>
    public long Start(string stage)
    {
        Require(stage);
        return _time.GetTimestamp();
    }

    /// <summary>Adds the time since <paramref name="started"/> to <paramref name="stage"/>.</summary>
    /// <param name="stage">A name from <see cref="CheckStages"/>.</param>
    /// <param name="started">From <see cref="Start"/>.</param>
    public void AddSince(string stage, long started) =>
        Add(new StageTiming(stage, (long)_time.GetElapsedTime(started).TotalMilliseconds));

    /// <summary>
    /// The result's <c>timing</c>: <c>startedAt</c> the process start, the duration from it to now,
    /// and the stages so far.
    /// </summary>
    /// <returns>The timing.</returns>
    public CheckTiming Timing() => new(
        _processStart.ToUniversalTime(),
        _startupMs + (long)_time.GetElapsedTime(_created).TotalMilliseconds,
        Stages);

    private static void Require(string stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (!CheckStages.Order.Contains(stage, StringComparer.Ordinal))
            throw new ArgumentException($"'{stage}' is not a check stage.", nameof(stage));
    }
}
