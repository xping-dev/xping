// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security;

namespace Xping.Cli.Summary;

/// <summary>
/// A file Xping owns and replaces whole (Spec 036 §2, Spec 034 §3): written to
/// <c>&lt;path&gt;.&lt;pid&gt;.tmp</c> and moved over the target, its directories created.
/// </summary>
internal static class OwnedFile
{
    /// <summary>Writes <paramref name="bytes"/> to <paramref name="path"/>; the temp file is deleted if the write fails.</summary>
    /// <param name="path">The path; a relative one is resolved against <paramref name="baseDirectory"/>.</param>
    /// <param name="bytes">The whole content.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <param name="baseDirectory">Where a relative path starts; null when the path is absolute.</param>
    /// <returns>Null when written; else the write failure, for the caller's diagnostic.</returns>
    public static async Task<Exception?> ReplaceAsync(
        string path, byte[] bytes, CancellationToken cancellationToken, string? baseDirectory = null)
    {
        string? temp = null;
        bool moved = false;
        try
        {
            // Inside the try: a path the OS can't take is the user's to fix, not a bug.
            string full = baseDirectory is null ? path : Path.GetFullPath(path, baseDirectory);
            if (Path.GetDirectoryName(full) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);

            temp = $"{full}.{Environment.ProcessId}.tmp";
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temp, full, overwrite: true);
            moved = true;
            return null;
        }
        catch (Exception ex) when (IsWriteFailure(ex))
        {
            return ex;
        }
        finally
        {
            if (!moved && temp is not null)
                TryDelete(temp);
        }
    }

    /// <summary>The exceptions a file write throws for a bad path or a refused write.</summary>
    /// <param name="ex">The exception.</param>
    /// <returns>True for a write failure, not a bug.</returns>
    public static bool IsWriteFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;

    /// <summary>The OS message without its trailing period, so a sentence can end in its own.</summary>
    /// <param name="ex">The write failure.</param>
    /// <returns>The message.</returns>
    public static string Reason(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex.Message.TrimEnd().TrimEnd('.');
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The write already failed; that is what the caller's diagnostic says.
        }
    }
}
