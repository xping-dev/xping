// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters;
using Xping.Reporters.Json;

namespace Xping.Cli.Reporting;

/// <summary>Builds the <c>--format</c> reporter with its destination (Spec 007 §11). A seam for tests.</summary>
internal interface IReporterFactory
{
    /// <summary>The reporter for <paramref name="format"/>.</summary>
    /// <param name="format">The <c>--format</c> value.</param>
    /// <param name="outputPath">The <c>--output</c> path; null for standard output.</param>
    /// <returns>The reporter.</returns>
    IReporter Create(ReportFormat format, string? outputPath);
}

/// <summary>The reporters the CLI ships.</summary>
internal sealed class ReporterFactory(ConsoleIO io) : IReporterFactory
{
    public IReporter Create(ReportFormat format, string? outputPath) => format switch
    {
        ReportFormat.Json => outputPath is null ? JsonReporter.ToWriter(io.Output) : JsonReporter.ToFile(outputPath),

        // Until Spec 037, sarif behaves as text (Spec 007 §7).
        ReportFormat.Text or ReportFormat.Sarif => new TextReporter(),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown format."),
    };
}

/// <summary>
/// <c>--format text</c>. The diagnostics are already on standard error, whatever the format, so
/// there is nothing more to write yet.
/// </summary>
/// <remarks>TODO(spec): Spec 034 writes the text report to stdout or <c>--output</c>.</remarks>
internal sealed class TextReporter : IReporter
{
    public string Name => "text";

    public Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Diagnostic>>([]);
}
