// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using Xping.History.Model;

namespace Xping.History.Projection;

/// <summary>
/// The run file of one environment of a job, or why none can be written (Spec 006 §5.1). Never both.
/// </summary>
public sealed record RunProjectionResult
{
    private RunProjectionResult(RunFile? file, RunProjectionRefusal? refusal)
    {
        File = file;
        Refusal = refusal;
    }

    /// <summary>The environment's run file. Null when refused.</summary>
    public RunFile? File { get; }

    /// <summary>Why nothing may be written; null when the projection succeeded.</summary>
    public RunProjectionRefusal? Refusal { get; }

    /// <summary>Whether the projection succeeded.</summary>
    [MemberNotNullWhen(true, nameof(File))]
    [MemberNotNullWhen(false, nameof(Refusal))]
    public bool Succeeded => Refusal is null;

    internal static RunProjectionResult Projected(RunFile file) => new(file, null);

    internal static RunProjectionResult Refused(RunProjectionRefusal refusal) => new(null, refusal);
}

/// <summary>Why a job can't be projected. Spec 040 maps each to its refusal exit code.</summary>
public enum RunProjectionRefusal
{
    /// <summary>No session carries a <c>run</c> block with a run id.</summary>
    NoRunId,

    /// <summary>The commit SHA is missing or not 40 or 64 lowercase hex characters (§5.4).</summary>
    InvalidCommitSha,

    /// <summary>The job attempt is empty or whitespace.</summary>
    InvalidJobAttempt,

    /// <summary>No job start, run start or session start time is known.</summary>
    NoStartTime,
}
