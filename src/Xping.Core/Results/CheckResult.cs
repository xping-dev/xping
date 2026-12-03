// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.Core.Results;

/// <summary>
/// What one <c>check</c> produced (Spec 007 §3): every reporter reads it. Build one with
/// <see cref="CheckResults"/>.
/// </summary>
/// <param name="SchemaVersion"><c>major.minor</c>; <see cref="CheckResultSchema.Current"/> when built.</param>
/// <param name="Producer">The tool that wrote it.</param>
/// <param name="Mode">How <c>check</c> ran. Null only when read from a file with an unknown value (§9).</param>
/// <param name="Outcome">What the check concluded (§6).</param>
/// <param name="ExitCode">The process exit code that goes with it (§6).</param>
/// <param name="Inputs">What <c>check</c> looked at.</param>
/// <param name="Policy">The policy applied; null for an error result that didn't resolve it.</param>
/// <param name="Findings">Findings that aren't suppressed, in <see cref="Findings.FindingOrder"/>.</param>
/// <param name="Suppressed">Suppressed findings, in the same order.</param>
/// <param name="Diagnostics">Every diagnostic of the run, in <see cref="DiagnosticOrder"/>.</param>
/// <param name="Timing">How long it took; null only when the caller passes none (tests).</param>
public sealed record CheckResult(
    string SchemaVersion,
    ProducerInfo Producer,
    CheckMode? Mode,
    CheckOutcome Outcome,
    int ExitCode,
    CheckInputs Inputs,
    PolicySummary? Policy,
    IReadOnlyList<ReportedFinding> Findings,
    IReadOnlyList<ReportedFinding> Suppressed,
    IReadOnlyList<Diagnostic> Diagnostics,
    CheckTiming? Timing)
{
    /// <inheritdoc />
    public bool Equals(CheckResult? other) =>
        other is not null
        && string.Equals(SchemaVersion, other.SchemaVersion, StringComparison.Ordinal)
        && Producer == other.Producer
        && Mode == other.Mode
        && Outcome == other.Outcome
        && ExitCode == other.ExitCode
        && Inputs == other.Inputs
        && Policy == other.Policy
        && ListEquality.Equal(Findings, other.Findings)
        && ListEquality.Equal(Suppressed, other.Suppressed)
        && ListEquality.Equal(Diagnostics, other.Diagnostics)
        && Timing == other.Timing;

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(SchemaVersion, Producer, Mode, Outcome, ExitCode, ListEquality.Hash(Findings));
}

/// <summary>The tool that wrote a check result (Spec 007 §3.1).</summary>
/// <param name="Name"><c>xping</c>.</param>
/// <param name="Version">The CLI's informational version (<c>0.4.0+abc1234</c>).</param>
public sealed record ProducerInfo(string Name, string Version)
{
    /// <summary>The producer name of the open-source CLI.</summary>
    public const string XpingName = "xping";

    /// <summary>The open-source CLI at <paramref name="version"/>.</summary>
    /// <param name="version">The informational version.</param>
    /// <returns>The producer.</returns>
    public static ProducerInfo Xping(string version) => new(XpingName, version);
}

/// <summary>How long a check took (Spec 007 §3.4).</summary>
/// <param name="StartedAt">When it started; written in UTC to the millisecond.</param>
/// <param name="DurationMs">The whole run.</param>
/// <param name="Stages">Each stage once with its total time, in Spec 038 §7.1's order.</param>
public sealed record CheckTiming(DateTimeOffset StartedAt, long DurationMs, IReadOnlyList<StageTiming> Stages)
{
    /// <inheritdoc />
    public bool Equals(CheckTiming? other) =>
        other is not null
        && StartedAt == other.StartedAt
        && DurationMs == other.DurationMs
        && ListEquality.Equal(Stages, other.Stages);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(StartedAt, DurationMs, ListEquality.Hash(Stages));
}

/// <summary>One stage of a check (Spec 007 §3.4).</summary>
/// <param name="Name">The stage; an open set owned by Spec 038.</param>
/// <param name="DurationMs">Its total time.</param>
public sealed record StageTiming(string Name, long DurationMs);

/// <summary>The check result schema (<c>schema/check-result.schema.json</c>).</summary>
public static class CheckResultSchema
{
    /// <summary>The version written, as <c>major.minor</c>. A test keeps it equal to the schema's <c>const</c>.</summary>
    public const string Current = "1.0";

    /// <summary>The major version of <see cref="Current"/>.</summary>
    public const int CurrentMajor = 1;
}
