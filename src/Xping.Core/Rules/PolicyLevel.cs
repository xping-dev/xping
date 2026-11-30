// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>
/// The policy level a finding ends up with (Spec 004 §3.1). Ordered: each value is stricter than
/// the one before.
/// </summary>
public enum PolicyLevel
{
    /// <summary>The finding is dropped.</summary>
    Off,

    /// <summary>Reported.</summary>
    Info,

    /// <summary>Reported as a warning.</summary>
    Warn,

    /// <summary>Reported, and the check fails.</summary>
    Block,
}
