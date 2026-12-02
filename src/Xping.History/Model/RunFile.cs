// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.History.Model;

/// <summary>
/// A run file, <c>runs/&lt;name&gt;.json</c> (Spec 006 §5): a slim projection of one job's sessions.
/// Never edited once written. Holds only tests that ran.
/// </summary>
public sealed record RunFile
{
    /// <summary>The Xping CLI that wrote the file.</summary>
    public required HistoryProducer Producer { get; init; }

    /// <summary>The job.</summary>
    public required RunInfo Run { get; init; }

    /// <summary>Whether <c>xping backfill</c> wrote the file.</summary>
    public bool Backfilled { get; init; }

    /// <summary>
    /// The job's environment. Its runner name is sensitive and never written, whatever this holds.
    /// </summary>
    public required SessionEnvironment Environment { get; init; }

    /// <summary>The FQN → fingerprint aliases the job's executions imply (Spec 006 §8.1).</summary>
    public IReadOnlyList<RunAlias> Aliases { get; init; } = [];

    /// <summary>The tests that ran, one per key and target.</summary>
    public IReadOnlyList<RunTest> Tests { get; init; } = [];
}

/// <summary>The job a run file records (Spec 006 §5.1).</summary>
public sealed record RunInfo
{
    /// <summary>The CI provider.</summary>
    public required CiProvider Provider { get; init; }

    /// <summary>The repository as the provider names it.</summary>
    public string? Repository { get; init; }

    /// <summary>The provider's run id.</summary>
    public required string RunId { get; init; }

    /// <summary>The CI-level re-run number, from 1.</summary>
    public int? RunAttempt { get; init; }

    /// <summary>The job-level attempt, as a string (GitLab: the job id).</summary>
    public required string JobAttempt { get; init; }

    /// <summary>The commit tested: 40 or 64 lowercase hex characters.</summary>
    public required string CommitSha { get; init; }

    /// <summary>The branch.</summary>
    public string? Branch { get; init; }

    /// <summary>The job's start time. Decides the run's order (Spec 006 §7.1).</summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>When the file was written. Information only.</summary>
    public required DateTimeOffset RecordedAt { get; init; }
}

/// <summary>An FQN key whose history carries over to a fingerprint key (Spec 002 §8).</summary>
/// <param name="From">The FQN key.</param>
/// <param name="To">The fingerprint key.</param>
public sealed record RunAlias(string From, string To);

/// <summary>One test (key and target) in one job (Spec 006 §5.2).</summary>
public sealed record RunTest
{
    /// <summary>The identity key.</summary>
    public required string Key { get; init; }

    /// <summary>The build target; null when the executions had none.</summary>
    public string? Target { get; init; }

    /// <summary>How the run ended.</summary>
    public required RunOutcome Outcome { get; init; }

    /// <summary>The last attempt's duration in milliseconds; null for <see cref="RunOutcome.Fail"/>.</summary>
    public double? DurationMs { get; init; }

    /// <summary>The timeout the last attempt declared; null when unknown.</summary>
    public TimeoutBudget? TimeoutBudget { get; init; }

    /// <summary>
    /// The counted attempts, by origin then number. Empty when the test ran once, as initial number
    /// 1, and passed.
    /// </summary>
    public IReadOnlyList<RunAttempt> Attempts { get; init; } = [];
}

/// <summary>One counted attempt of a test in a job.</summary>
public sealed record RunAttempt
{
    /// <summary>The attempt number, from 1.</summary>
    public required int Number { get; init; }

    /// <summary>What started the attempt.</summary>
    public required AttemptOrigin Origin { get; init; }

    /// <summary>How the attempt ended.</summary>
    public required AttemptOutcome Outcome { get; init; }

    /// <summary>The duration in milliseconds; null when unknown.</summary>
    public double? DurationMs { get; init; }

    /// <summary>The failure signature, as stored in the session.</summary>
    public FailureSignature? Signature { get; init; }

    /// <summary>The redacted failure message excerpt, when enabled (Spec 006 §5.3).</summary>
    public string? Excerpt { get; init; }
}

/// <summary>How a counted attempt ended.</summary>
public enum AttemptOutcome
{
    /// <summary>Passed.</summary>
    Pass,

    /// <summary>Failed.</summary>
    Fail,

    /// <summary>Timed out. Counts as a failure.</summary>
    Timeout,
}
