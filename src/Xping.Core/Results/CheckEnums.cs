// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Results;

/// <summary>How <c>check</c> was run (Spec 007 §3.1).</summary>
public enum CheckMode
{
    /// <summary>In CI.</summary>
    Ci,

    /// <summary><c>check --local</c> (Spec 039).</summary>
    Local,

    /// <summary>The hidden <c>analyze</c> command (Spec 027).</summary>
    Batch,
}

/// <summary>What a check concluded (Spec 007 §6).</summary>
public enum CheckOutcome
{
    /// <summary>No findings, or only <c>info</c>.</summary>
    Pass,

    /// <summary>The highest level is <c>warn</c>.</summary>
    Warn,

    /// <summary>A finding is at <c>block</c>.</summary>
    Block,

    /// <summary><c>check</c> couldn't finish.</summary>
    Error,
}

/// <summary>Who wrote the pull request, as Spec 050 decides (Spec 007 §5).</summary>
public enum Authorship
{
    /// <summary>A coding agent.</summary>
    Agent,

    /// <summary>A person.</summary>
    Human,

    /// <summary>Not known.</summary>
    Unknown,
}

/// <summary>Which policy was applied (Spec 007 §5, Q18).</summary>
public enum AppliedPolicy
{
    /// <summary>The base policy.</summary>
    Base,

    /// <summary>The base policy with the config's <c>agents</c> overlay.</summary>
    Agent,
}

/// <summary>Where a suppression comes from (Spec 007 §4.3).</summary>
public enum SuppressionSource
{
    /// <summary>An <c>xping:ignore</c> comment in the test.</summary>
    Inline,

    /// <summary>An entry in <c>.xping.yml</c>.</summary>
    Config,
}

/// <summary>What became of one result file (Spec 007 §3.2).</summary>
public enum ResultFileState
{
    /// <summary>Read.</summary>
    Imported,

    /// <summary>Not read; a diagnostic says why.</summary>
    Failed,
}

/// <summary>Whether history was read (Spec 007 §3.2).</summary>
public enum HistoryState
{
    /// <summary>Read.</summary>
    Available,

    /// <summary>There is no history ref.</summary>
    Missing,

    /// <summary>The history couldn't be read; a diagnostic says why.</summary>
    Unreadable,
}
