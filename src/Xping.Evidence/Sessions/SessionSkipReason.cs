// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Evidence.Sessions;

/// <summary>Why CI store selection left a session out (Spec 022 §7.1, XPD034).</summary>
public enum SessionSkipReason
{
    /// <summary>The session has no <c>run</c>, and others record this run (or this is a re-run).</summary>
    NoRunRecorded,

    /// <summary>Its provider or run id is not the context's.</summary>
    AnotherRun,

    /// <summary>Its run attempt is later than the context's.</summary>
    LaterAttempt,

    /// <summary>A run attempt is recorded on one side only: the SDK's detection and Spec 008's disagree.</summary>
    AttemptNotRecorded,

    /// <summary>A later attempt's session of the same environment covers every one of its projects.</summary>
    Superseded,
}
