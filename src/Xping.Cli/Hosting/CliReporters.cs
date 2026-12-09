// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;
using Xping.Reporters;

namespace Xping.Cli.Hosting;

/// <summary>Builds the <c>--format</c> reporter with its destination (Spec 034 §10). A seam for tests.</summary>
internal interface IReporterFactory
{
    /// <summary>The reporter for <paramref name="format"/>.</summary>
    /// <param name="format">The <c>--format</c> value.</param>
    /// <param name="outputPath">The <c>--output</c> path; null for standard output.</param>
    /// <param name="scrubber">Scrubs the reporter's own diagnostics.</param>
    /// <returns>The reporter.</returns>
    IReporter Create(ReportFormat format, string? outputPath, MessageScrubber scrubber);

    /// <summary>Where a command's own report goes: <c>stats</c> writes totals, not a check result (Spec 083 §4.5).</summary>
    /// <param name="outputPath">The <c>--output</c> path; null for standard output.</param>
    /// <returns>Standard output or the file.</returns>
    ReportDestination Destination(string? outputPath);
}

/// <summary>The reporters <see cref="ReporterFactory"/> builds, writing to this invocation's stdout or <c>--output</c>.</summary>
internal sealed class CliReporters(ConsoleIO io) : IReporterFactory
{
    public IReporter Create(ReportFormat format, string? outputPath, MessageScrubber scrubber) =>
        ReporterFactory.Create(format, Destination(outputPath), scrubber);

    public ReportDestination Destination(string? outputPath) => outputPath is null
        ? new StandardOutputDestination(io.OutputStream, io.Output, io.OutputGlyphs)
        : new FileDestination(outputPath);
}
