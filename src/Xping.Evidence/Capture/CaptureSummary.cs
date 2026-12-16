// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Serialization;
using Xping.Core.Rerun;
using Xping.Session.Models;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;

namespace Xping.Evidence.Capture;

/// <summary>
/// A capture group's <c>summary.json</c> as <c>xping capture</c> writes it (Spec 080 §5.2,
/// <c>schema/capture.schema.json</c>).
/// </summary>
/// <remarks>
/// Readers use <see cref="CaptureSummaryReader"/>, which reads only what selection needs and
/// accepts any minor of major 1.
/// </remarks>
public sealed record CaptureSummary
{
    /// <summary>The <c>schemaVersion</c> this code writes.</summary>
    public const string CurrentSchemaVersion = "1.0";

    /// <summary>The producer name of everything <c>capture</c> writes.</summary>
    public const string ProducerName = "xping-capture";

    /// <summary>Gets the schema version. First in the file, so a reader's head read finds it (§6.1).</summary>
    [JsonPropertyOrder(-2)]
    public string SchemaVersion { get; } = CurrentSchemaVersion;

    /// <summary>Gets the capture call's id. Second in the file (§6.1).</summary>
    [JsonPropertyOrder(-1)]
    public required Guid CaptureId { get; init; }

    /// <summary>Gets what wrote the group.</summary>
    public required SessionProducer Producer { get; init; }

    /// <summary>Gets how far the capture got.</summary>
    public required CaptureState State { get; init; }

    /// <summary>Gets when the capture started, UTC.</summary>
    public required DateTime StartedAt { get; init; }

    /// <summary>Gets when the summary was last written, UTC.</summary>
    public required DateTime EndedAt { get; init; }

    /// <summary>Gets the CI run; null without one.</summary>
    public CaptureRun? Run { get; init; }

    /// <summary>Gets the commit at <c>HEAD</c> when the capture started; null outside git.</summary>
    public string? HeadCommit { get; init; }

    /// <summary>Gets the first run's environment key.</summary>
    public string? EnvironmentKey { get; init; }

    /// <summary>Gets the test command.</summary>
    public required CaptureCommandResult Command { get; init; }

    /// <summary>Gets what the first run gave.</summary>
    public required CaptureFirstRun FirstRun { get; init; }

    /// <summary>Gets the re-runs; null when none was planned.</summary>
    public CaptureRerun? Rerun { get; init; }

    /// <summary>Writes the summary as JSON, indented, with a final line break.</summary>
    /// <returns>The file's text.</returns>
    public string Write() => JsonSerializer.Serialize(this, XpingSerializerOptions.IndentedOptions) + "\n";
}

/// <summary>How far a capture got.</summary>
public enum CaptureState
{
    /// <summary>The first run is written; re-runs may follow. Still there later: <c>capture</c> was killed.</summary>
    Rerunning,

    /// <summary>Everything ran.</summary>
    Complete,

    /// <summary>A signal or Ctrl+C stopped it.</summary>
    Cancelled,
}

/// <summary>The CI run a group belongs to.</summary>
/// <param name="Provider">The provider.</param>
/// <param name="RunId">The provider's run id.</param>
/// <param name="RunAttempt">The run attempt; null on providers without one.</param>
public sealed record CaptureRun(CiProvider Provider, string? RunId, int? RunAttempt)
{
    /// <summary>The same run as a session's <c>run</c>.</summary>
    /// <returns>The run block.</returns>
    public RunContext ToRunContext() => new() { Provider = Provider, RunId = RunId, RunAttempt = RunAttempt };
}

/// <summary>The test command's result.</summary>
/// <param name="Program">Its program's file name. Never the arguments: they may hold secrets.</param>
/// <param name="ExitCode">Its exit code, and <c>capture</c>'s.</param>
/// <param name="DurationMs">Its wall time in milliseconds.</param>
public sealed record CaptureCommandResult(string Program, int ExitCode, long DurationMs);

/// <summary>What the first run gave.</summary>
/// <param name="Files">How many result files were read.</param>
/// <param name="Sessions">The session files' names.</param>
/// <param name="FailedTests">How many tests failed.</param>
public sealed record CaptureFirstRun(int Files, IReadOnlyList<string> Sessions, int FailedTests);

/// <summary>The re-runs.</summary>
public sealed record CaptureRerun
{
    /// <summary>Gets the runner.</summary>
    public required RerunRunner Runner { get; init; }

    /// <summary>Gets why nothing can be re-run; null when something can.</summary>
    public RerunUnavailableReason? Unavailable { get; init; }

    /// <summary>Gets how many tests were picked to re-run.</summary>
    public required int SelectedTests { get; init; }

    /// <summary>Gets the attempts, in order.</summary>
    public required IReadOnlyList<CaptureAttempt> Attempts { get; init; }

    /// <summary>Gets the failed tests without a re-run in some attempt.</summary>
    public required IReadOnlyList<CaptureNotReRun> NotReRun { get; init; }
}

/// <summary>One re-run attempt.</summary>
/// <param name="Number">From 1.</param>
/// <param name="Sessions">The session files' names: one per first-run environment that read an execution (§4.7).</param>
/// <param name="DurationMs">Its wall time in milliseconds.</param>
/// <param name="Invocations">Its invocations, in plan order.</param>
public sealed record CaptureAttempt(
    int Number, IReadOnlyList<string> Sessions, long DurationMs, IReadOnlyList<CaptureInvocation> Invocations);

/// <summary>One process of a re-run attempt.</summary>
/// <param name="Scope">What its filter selects.</param>
/// <param name="Keys">How many selected tests it covers.</param>
/// <param name="State">What happened to it.</param>
/// <param name="ExitCode">Its exit code; null unless it ran.</param>
/// <param name="DurationMs">Its wall time in milliseconds; null when it was never started.</param>
public sealed record CaptureInvocation(
    RerunScope Scope, int Keys, CaptureInvocationState State, int? ExitCode, long? DurationMs);

/// <summary>What happened to a re-run invocation (§4.5).</summary>
public enum CaptureInvocationState
{
    /// <summary>It exited, whatever the code.</summary>
    Ran,

    /// <summary>A batch file with an argument <c>cmd.exe</c> would misread. Never started.</summary>
    NotCmdSafe,

    /// <summary>The program couldn't be started.</summary>
    NotStarted,

    /// <summary>The time budget ran out while it ran.</summary>
    TimedOut,

    /// <summary>A signal or Ctrl+C stopped it.</summary>
    Cancelled,
}

/// <summary>A failed test without a re-run in some attempt.</summary>
/// <param name="Key">Its identity key.</param>
/// <param name="Target">Its target; null when it has none.</param>
/// <param name="Assembly">Its assembly; null when it has none.</param>
/// <param name="Reason">The first reason.</param>
public sealed record CaptureNotReRun(string Key, string? Target, string? Assembly, CaptureNotReRunReason Reason);

/// <summary>Why a failed test was not re-run. The last four are Spec 081's skip reasons.</summary>
public enum CaptureNotReRunReason
{
    /// <summary>Past <c>--max-tests</c>.</summary>
    TestCap,

    /// <summary>The time budget ran out.</summary>
    TimeCap,

    /// <summary>The capture was cancelled.</summary>
    Cancelled,

    /// <summary>Its invocation wasn't safe for a batch file.</summary>
    NotCmdSafe,

    /// <summary>Its invocation's program couldn't be started.</summary>
    NotStarted,

    /// <summary>Its invocation ran but reported no result for it.</summary>
    NoResult,

    /// <summary>Two tests matched it.</summary>
    Ambiguous,

    /// <summary>Nothing can be re-run.</summary>
    Unavailable,

    /// <summary>Its key stands for several tests.</summary>
    Indistinct,

    /// <summary>The result carried a custom display name.</summary>
    CustomName,

    /// <summary>Its command line would be too long.</summary>
    TooLong,

    /// <summary>The result has no value for a placeholder of the template.</summary>
    NoValue,
}
