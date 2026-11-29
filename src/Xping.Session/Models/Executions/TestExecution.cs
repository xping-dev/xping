// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Serialization;

namespace Xping.Session.Models.Executions;

/// <summary>
/// One run of one test (Spec 001 §3.4). A retried test appears once per attempt.
/// </summary>
public sealed record TestExecution
{
    /// <summary>Which test ran.</summary>
    public required TestIdentity Identity { get; init; }

    /// <summary>
    /// The build target of the test binary, when one job runs a project for several targets
    /// (<c>net8.0</c>).
    /// </summary>
    public string? Target { get; init; }

    /// <summary>Which run of the test in this job this is.</summary>
    public required Attempt Attempt { get; init; }

    /// <summary>How the run ended.</summary>
    public required TestOutcome Outcome { get; init; }

    /// <summary>How long the run took. Written as <c>durationMs</c>.</summary>
    [JsonPropertyName("durationMs")]
    public TimeSpan? Duration { get; init; }

    /// <summary>When the run started, in UTC. Its end is <see cref="StartedAt"/> + <see cref="Duration"/>.</summary>
    public DateTime? StartedAt { get; init; }

    /// <summary>The timeout the test declared. Absent: unknown.</summary>
    public TimeoutBudget? TimeoutBudget { get; init; }

    /// <summary>
    /// Why the run failed. Only on <see cref="TestOutcome.Failed"/> and
    /// <see cref="TestOutcome.Timeout"/>, and may be absent there too.
    /// </summary>
    public Failure? Failure { get; init; }
}
