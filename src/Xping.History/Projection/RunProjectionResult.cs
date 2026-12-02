// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using Xping.History.Model;

namespace Xping.History.Projection;

/// <summary>
/// The run files of one job, or why none can be written (Spec 006 §5.1). Never both.
/// </summary>
public sealed record RunProjectionResult
{
    private RunProjectionResult(IReadOnlyList<RunFile> files, RunProjectionRefusal? refusal)
    {
        Files = files;
        Refusal = refusal;
    }

    /// <summary>One run file per environment key, by key. Empty when refused.</summary>
    public IReadOnlyList<RunFile> Files { get; }

    /// <summary>Why nothing may be written; null when the projection succeeded.</summary>
    public RunProjectionRefusal? Refusal { get; }

    /// <summary>Whether the projection succeeded.</summary>
    [MemberNotNullWhen(false, nameof(Refusal))]
    public bool Succeeded => Refusal is null;

    internal static RunProjectionResult Projected(IReadOnlyList<RunFile> files) => new(files, null);

    internal static RunProjectionResult Refused(RunProjectionRefusal refusal) => new([], refusal);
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
