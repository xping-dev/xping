// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Results;

namespace Xping.Reporters.Text;

/// <summary>
/// <c>--format text</c> (Spec 034 §5–§7): <see cref="TextReport"/> to standard output, where the
/// diagnostics are counted (stderr lists them), or to an <c>--output</c> file, which lists them.
/// </summary>
/// <param name="destination">Standard output or the <c>--output</c> file.</param>
/// <param name="scrubber">Scrubs the path and OS message of an unwritable output.</param>
public sealed class TextReporter(ReportDestination destination, MessageScrubber scrubber) : IReporter
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly ReportDestination _destination = destination ?? throw new ArgumentNullException(nameof(destination));
    private readonly MessageScrubber _scrubber = scrubber ?? throw new ArgumentNullException(nameof(scrubber));

    /// <inheritdoc />
    public string Name => "text";

    /// <inheritdoc />
    public async Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        switch (_destination)
        {
            case StandardOutputDestination stdout:
                await StandardOutput.WriteAsync(stdout, Render(result, stdout.Glyphs, DiagnosticsForm.Count), cancellationToken)
                    .ConfigureAwait(false);
                return [];
            case FileDestination file:
                // A file is read later, in an editor or a UTF-8 log: Unicode glyphs.
                byte[] bytes = Utf8.GetBytes(Render(result, ReportGlyphs.Unicode, DiagnosticsForm.List));
                return await OutputFile.WriteAsync(file.Path, bytes, _scrubber, cancellationToken).ConfigureAwait(false);
            default:
                throw new InvalidOperationException($"Unknown destination {_destination.GetType().Name}.");
        }
    }

    // Rendered whole before the destination is touched, as the JSON reporter does.
    private static string Render(CheckResult result, ReportGlyphs glyphs, DiagnosticsForm diagnostics)
    {
        using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        TextReport.Write(result, text, glyphs, diagnostics);
        return text.ToString();
    }
}
