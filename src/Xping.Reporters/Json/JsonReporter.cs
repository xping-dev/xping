// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Results;

namespace Xping.Reporters.Json;

/// <summary>
/// <c>--format json</c> (Spec 007 §7, §11): the check result, written by <see cref="CheckResultJson"/>,
/// to standard output or to an <c>--output</c> file.
/// </summary>
public sealed class JsonReporter : IReporter
{
    private readonly TextWriter? _output;
    private readonly string? _path;

    private JsonReporter(TextWriter? output, string? path)
    {
        _output = output;
        _path = path;
    }

    /// <inheritdoc />
    public string Name => "json";

    /// <summary>A reporter that writes to standard output, which then carries only the JSON.</summary>
    /// <param name="output">Standard output.</param>
    /// <returns>The reporter.</returns>
    public static JsonReporter ToWriter(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return new JsonReporter(output, null);
    }

    /// <summary>A reporter that writes to a file, replacing it.</summary>
    /// <param name="path">The <c>--output</c> path, as given. An empty one is reported as unwritable when written.</param>
    /// <returns>The reporter.</returns>
    public static JsonReporter ToFile(string path)
    {
        // Not ThrowIfNullOrEmpty: `--output ""` is the user's mistake, so it becomes XPD046 (§11), not exit 70.
        ArgumentNullException.ThrowIfNull(path);
        return new JsonReporter(null, path);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        // Serialized before the destination is touched: a model the writer refuses is a bug, and
        // must not leave a half-written file behind.
        using var buffer = new MemoryStream();
        CheckResultJson.Write(result, buffer);

        if (_output is not null)
        {
            // The writer's bytes are UTF-8; as text they keep their LF line ends and final newline.
            await _output.WriteAsync(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).AsMemory(), cancellationToken)
                .ConfigureAwait(false);
            await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
            return [];
        }

        try
        {
            await File.WriteAllBytesAsync(_path!, buffer.ToArray(), cancellationToken).ConfigureAwait(false);
            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A bad --output path is the user's to fix, not a bug (§11): exit 2, not 70.
            return [DiagnosticCodes.Create(DiagnosticCodes.OutputUnwritable, $"cannot write {_path}: {ex.Message}")];
        }
    }
}
