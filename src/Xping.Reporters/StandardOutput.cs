// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Reporters;

/// <summary>Writes a report to standard output (Spec 034 §3).</summary>
internal static class StandardOutput
{
    /// <summary>
    /// Writes <paramref name="bytes"/> to the raw stream, after flushing the writer so nothing
    /// written earlier lands after them.
    /// </summary>
    /// <param name="destination">Standard output.</param>
    /// <param name="bytes">UTF-8 bytes.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task.</returns>
    public static async Task WriteAsync(StandardOutputDestination destination, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        try
        {
            await destination.Writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            await destination.Stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await destination.Stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // A closed stdout (a broken pipe) is not an error: the reader went away, and the exit
            // code still says what happened.
        }
    }

    /// <summary>Writes <paramref name="text"/> through the writer, ignoring a closed stdout.</summary>
    /// <param name="destination">Standard output.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task.</returns>
    public static async Task WriteAsync(StandardOutputDestination destination, string text, CancellationToken cancellationToken)
    {
        try
        {
            await destination.Writer.WriteAsync(text.AsMemory(), cancellationToken).ConfigureAwait(false);
            await destination.Writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // As above: a reader that went away is not a failure to report.
        }
    }
}
