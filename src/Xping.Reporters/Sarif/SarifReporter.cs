// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Results;

namespace Xping.Reporters.Sarif;

/// <summary>
/// <c>--format sarif</c> (Spec 037 §3): the SARIF log, written by <see cref="SarifLog"/>, to
/// standard output or to an <c>--output</c> file, as <c>json</c> is.
/// </summary>
/// <param name="destination">Standard output or the <c>--output</c> file.</param>
/// <param name="scrubber">Scrubs the path and OS message of an unwritable output.</param>
public sealed class SarifReporter(ReportDestination destination, MessageScrubber scrubber) : IReporter
{
    private readonly ReportDestination _destination = destination ?? throw new ArgumentNullException(nameof(destination));
    private readonly MessageScrubber _scrubber = scrubber ?? throw new ArgumentNullException(nameof(scrubber));

    /// <inheritdoc />
    public string Name => "sarif";

    /// <inheritdoc />
    public async Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        // Serialized before the destination is touched, so a bug never leaves half a log behind.
        using var buffer = new MemoryStream();
        SarifLog.Write(result, buffer);
        ReadOnlyMemory<byte> bytes = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);

        switch (_destination)
        {
            case StandardOutputDestination stdout:
                await StandardOutput.WriteAsync(stdout, bytes, cancellationToken).ConfigureAwait(false);
                return [];
            case FileDestination file:
                return await OutputFile.WriteAsync(file.Path, bytes, _scrubber, cancellationToken).ConfigureAwait(false);
            default:
                throw new InvalidOperationException($"Unknown destination {_destination.GetType().Name}.");
        }
    }
}
