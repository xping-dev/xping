// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Capture;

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
