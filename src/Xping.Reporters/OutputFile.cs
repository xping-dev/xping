// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Results;

namespace Xping.Reporters;

/// <summary>Writes an <c>--output</c> file whole or not at all (Spec 034 §3).</summary>
internal static class OutputFile
{
    /// <summary>
    /// Creates missing parent directories, writes <c>&lt;path&gt;.&lt;pid&gt;.tmp</c> beside the file,
    /// then moves it over <paramref name="path"/>, so a reader never sees half a report.
    /// </summary>
    /// <param name="path">The path as given.</param>
    /// <param name="bytes">The whole content.</param>
    /// <param name="scrubber">Scrubs the path and the OS message of a failure.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Nothing, or one <see cref="DiagnosticCodes.OutputUnwritable"/>.</returns>
    public static async Task<IReadOnlyList<Diagnostic>> WriteAsync(
        string path, ReadOnlyMemory<byte> bytes, MessageScrubber scrubber, CancellationToken cancellationToken)
    {
        string? temp = null;
        bool moved = false;
        try
        {
            string full = Path.GetFullPath(path);
            if (Path.GetDirectoryName(full) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);

            temp = $"{full}.{Environment.ProcessId}.tmp";
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temp, full, overwrite: true);
            moved = true;
            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A bad --output path is the user's to fix, not a bug: exit 2, not 70 (Spec 007 §11).
            return [DiagnosticCodes.Create(DiagnosticCodes.OutputUnwritable, scrubber.ScrubMessage($"cannot write {path}: {ex.Message}"))];
        }
        finally
        {
            // Any write that did not complete, cancellation included, leaves no temp file behind.
            if (!moved && temp is not null)
                TryDelete(temp);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The write already failed; that is what the diagnostic says.
        }
    }
}
