// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.History.Model;

/// <summary>
/// A stats shard, <c>stats/tests/&lt;xx&gt;.json</c> (Spec 006 §6.2). Every case, environment and
/// target of one declaration is in one shard (<see cref="HistoryPaths.Shard"/>).
/// </summary>
public sealed record StatsShard
{
    /// <summary>The entries, one per key, environment key and target.</summary>
    public IReadOnlyList<StatsEntry> Entries { get; init; } = [];
}

/// <summary>
/// One test's lifetime counters and recent window in one environment and target (Spec 006 §6.3,
/// Spec 004 §7.4 <c>TestBaseline</c>).
/// </summary>
public sealed record StatsEntry
{
    /// <summary>The identity key.</summary>
    public required string Key { get; init; }

    /// <summary>The environment key.</summary>
    public required string EnvironmentKey { get; init; }

    /// <summary>The build target; null when the executions had none.</summary>
    public string? Target { get; init; }

    /// <summary>Lifetime run count, from 1.</summary>
    public required int Runs { get; init; }

    /// <summary>Runs with outcome <see cref="RunOutcome.Flaky"/>.</summary>
    public required int FlakyRuns { get; init; }

    /// <summary>Runs with outcome <see cref="RunOutcome.Fail"/>.</summary>
    public required int FinalFailures { get; init; }

    /// <summary>Runs after the last fail or flaky run, or all runs when there was none.</summary>
    public required int RunsSinceLastFailure { get; init; }

    /// <summary><c>startedAt</c> of the earliest run.</summary>
    public required DateTimeOffset FirstSeen { get; init; }

    /// <summary><c>startedAt</c> of the latest fail or flaky run; null when there was none.</summary>
    public DateTimeOffset? LastFailure { get; init; }

    /// <summary>The newest samples, oldest first. Never empty.</summary>
    public required IReadOnlyList<WindowSample> Window { get; init; }
}

/// <summary>One run in an entry's window (Spec 006 §6.3). Written as a positional array.</summary>
/// <param name="StartedAt">The run's <c>startedAt</c>; written as Unix milliseconds.</param>
/// <param name="Outcome">How the run ended.</param>
/// <param name="DurationMs">The duration in milliseconds; null for <see cref="RunOutcome.Fail"/> or when unknown.</param>
/// <param name="Attempts">Counted attempts, from 1.</param>
/// <param name="Signature">The first failing attempt's signature; null for a pass or when it had none.</param>
public sealed record WindowSample(
    DateTimeOffset StartedAt,
    RunOutcome Outcome,
    double? DurationMs,
    int Attempts,
    FailureSignature? Signature = null);
