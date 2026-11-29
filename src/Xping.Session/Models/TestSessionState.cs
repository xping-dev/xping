// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Models;

/// <summary>Whether a session recorded the whole run.</summary>
public enum TestSessionState
{
    /// <summary>The run finished.</summary>
    Complete,

    /// <summary>
    /// The run stopped early: a crash, a cancel, a killed shard. Also how an unknown value from a
    /// newer minor is read, because it is the cautious reading.
    /// </summary>
    Partial,
}
