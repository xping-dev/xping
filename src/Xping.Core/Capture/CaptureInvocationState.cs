// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Capture;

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
