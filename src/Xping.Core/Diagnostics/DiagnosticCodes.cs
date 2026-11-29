// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Diagnostics;

/// <summary>
/// Diagnostic codes. A public contract: documented in <c>docs/reference/diagnostics.md</c>, and a
/// test keeps the two in sync. A code is never reused for a new meaning.
/// </summary>
public static class DiagnosticCodes
{
    /// <summary>No importer can read the file.</summary>
    public const string InputFormatUnknown = "XPD001";

    /// <summary>Malformed or truncated XML or JSON, or an invalid <c>schemaVersion</c>.</summary>
    public const string InputUnreadable = "XPD002";

    /// <summary>The file's major schema version is newer than this Xping reads.</summary>
    public const string SchemaVersionUnsupported = "XPD003";

    /// <summary>One execution is unusable; the rest of the file is read.</summary>
    public const string ExecutionSkipped = "XPD004";

    /// <summary>Returns the severity a code is always reported with.</summary>
    /// <param name="code">A code from this class.</param>
    /// <returns>Its severity.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The code is not defined here.</exception>
    public static DiagnosticSeverity SeverityOf(string code) => code switch
    {
        InputFormatUnknown or InputUnreadable or SchemaVersionUnsupported => DiagnosticSeverity.Error,
        ExecutionSkipped => DiagnosticSeverity.Warning,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Not a diagnostic code."),
    };

    /// <summary>Builds a diagnostic with the code's own severity.</summary>
    /// <param name="code">A code from this class.</param>
    /// <param name="message">What happened, for a person.</param>
    /// <param name="file">The input it is about, when there is one.</param>
    /// <param name="line">The line in <paramref name="file"/>, when known.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic Create(string code, string message, string? file = null, int? line = null) =>
        new(code, SeverityOf(code), message, file, line);
}
