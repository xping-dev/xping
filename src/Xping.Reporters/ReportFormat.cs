// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Reporters;

/// <summary>
/// The values of <c>--format</c> (Spec 007 §11). The PR comment and CI summary are side outputs
/// chosen by provider and capability (Specs 035, 036), not formats.
/// </summary>
public enum ReportFormat
{
    /// <summary>Human-readable terminal output.</summary>
    Text,

    /// <summary>The check result as JSON, for coding agents and scripts.</summary>
    Json,

    /// <summary>SARIF 2.1.0.</summary>
    Sarif,
}
