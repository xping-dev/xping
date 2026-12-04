// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;
using Xping.Reporters.Json;
using Xping.Reporters.Text;

namespace Xping.Reporters;

/// <summary>The <c>--format</c> reporters (Spec 034 §3, Spec 007 §11).</summary>
public static class ReporterFactory
{
    /// <summary>The reporter for <paramref name="format"/>, writing to <paramref name="destination"/>.</summary>
    /// <param name="format">The <c>--format</c> value.</param>
    /// <param name="destination">Standard output or the <c>--output</c> file.</param>
    /// <param name="scrubber">Scrubs the reporter's own diagnostics.</param>
    /// <returns>The reporter.</returns>
    public static IReporter Create(ReportFormat format, ReportDestination destination, MessageScrubber scrubber) => format switch
    {
        ReportFormat.Json => new JsonReporter(destination, scrubber),

        // TODO(spec 037): the SARIF reporter. Until then sarif behaves as text (Spec 007 §7).
        ReportFormat.Text or ReportFormat.Sarif => new TextReporter(destination, scrubber),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown format."),
    };
}
