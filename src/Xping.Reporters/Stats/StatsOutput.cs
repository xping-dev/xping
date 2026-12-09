// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Stats;

namespace Xping.Reporters.Stats;

/// <summary>
/// Writes <c>xping stats</c>'s totals to standard output or an <c>--output</c> file, as Spec 034 §3
/// writes a report: rendered whole first, JSON as UTF-8 bytes to stdout's stream, a file replaced atomically.
/// </summary>
public static class StatsOutput
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Renders <paramref name="report"/> in <paramref name="format"/> and writes it to <paramref name="destination"/>.</summary>
    /// <param name="report">The totals.</param>
    /// <param name="producer">The CLI.</param>
    /// <param name="format"><see cref="ReportFormat.Text"/> or <see cref="ReportFormat.Json"/>.</param>
    /// <param name="destination">Standard output or the <c>--output</c> file.</param>
    /// <param name="scrubber">Scrubs the path and OS message of an unwritable output.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Nothing, or one <see cref="DiagnosticCodes.OutputUnwritable"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is SARIF: <c>stats</c> has none.</exception>
    public static async Task<IReadOnlyList<Diagnostic>> WriteAsync(
        StatsReport report,
        ProducerInfo producer,
        ReportFormat format,
        ReportDestination destination,
        MessageScrubber scrubber,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(scrubber);

        switch (format, destination)
        {
            case (ReportFormat.Text, StandardOutputDestination stdout):
                await StandardOutput.WriteAsync(stdout, Text(report, producer), cancellationToken).ConfigureAwait(false);
                return [];
            case (ReportFormat.Json, StandardOutputDestination stdout):
                await StandardOutput.WriteAsync(stdout, Json(report, producer), cancellationToken).ConfigureAwait(false);
                return [];
            case (ReportFormat.Text, FileDestination file):
                return await OutputFile.WriteAsync(file.Path, Utf8.GetBytes(Text(report, producer)), scrubber, cancellationToken)
                    .ConfigureAwait(false);
            case (ReportFormat.Json, FileDestination file):
                return await OutputFile.WriteAsync(file.Path, Json(report, producer), scrubber, cancellationToken).ConfigureAwait(false);
            case (ReportFormat.Text or ReportFormat.Json, _):
                throw new InvalidOperationException($"Unknown destination {destination.GetType().Name}.");
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "stats writes text or JSON.");
        }
    }

    private static string Text(StatsReport report, ProducerInfo producer)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        StatsTextWriter.Write(report, producer, writer);
        return writer.ToString();
    }

    private static byte[] Json(StatsReport report, ProducerInfo producer)
    {
        using var buffer = new MemoryStream();
        StatsJsonWriter.Write(report, producer, buffer);
        return buffer.ToArray();
    }
}
