// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Runs;

/// <summary>
/// The kind of CI run (Spec 007 §3.2). Owned here, not by the providers, so the check result
/// (Core) and its reader (Reporters) can use it; Spec 008 maps provider events onto it.
/// </summary>
public enum RunEvent
{
    /// <summary>A pull or merge request.</summary>
    PullRequest,

    /// <summary>A merge queue or merge train.</summary>
    MergeQueue,

    /// <summary>A push to a branch.</summary>
    Push,

    /// <summary>A scheduled run.</summary>
    Scheduled,

    /// <summary>A run started by hand.</summary>
    Manual,

    /// <summary>A run triggered by another run.</summary>
    WorkflowRun,

    /// <summary>Any other trigger.</summary>
    Other,
}
