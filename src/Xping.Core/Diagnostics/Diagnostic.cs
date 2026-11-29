// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Diagnostics;

/// <summary>
/// Something Xping noticed about its inputs (Spec 001 §8). Never a finding: it never blocks and
/// can't be suppressed.
/// </summary>
/// <param name="Code">The code, from <see cref="DiagnosticCodes"/>.</param>
/// <param name="Severity">How bad it is.</param>
/// <param name="Message">What happened, for a person.</param>
/// <param name="File">The input it is about, when there is one.</param>
/// <param name="Line">The line in <paramref name="File"/>, when known.</param>
public sealed record Diagnostic(string Code, DiagnosticSeverity Severity, string Message, string? File = null, int? Line = null);

/// <summary>How bad a <see cref="Diagnostic"/> is.</summary>
public enum DiagnosticSeverity
{
    /// <summary>For information only.</summary>
    Info,

    /// <summary>Part of an input was unusable; the rest was read.</summary>
    Warning,

    /// <summary>An input was unusable. The command exits with <see cref="ExitCodes.InputError"/>.</summary>
    Error,
}
