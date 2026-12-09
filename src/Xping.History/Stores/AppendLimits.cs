// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Stores;

/// <summary>
/// The most one <see cref="IHistoryStore.AppendRunsAsync"/> call takes (Spec 026 §6.2), so one push
/// stays far below provider limits. Backfill splits larger work into batches.
/// </summary>
public static class AppendLimits
{
    /// <summary>The most files per call.</summary>
    public const int MaxFiles = 500;

    /// <summary>The most bytes per call, all files together.</summary>
    public const long MaxBytes = 256L * 1024 * 1024;
}

/// <summary>Path and batch checks every store applies the same way (Spec 006 §11, Spec 026 §2).</summary>
internal static class StorePaths
{
    public const string Stats = "stats/";

    // A normalized relative path: no empty, '.' or '..' segment, no backslash, so a change can't
    // escape its folder.
    public static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder, StringComparison.Ordinal)
        && path.Length > folder.Length
        && !path.Contains('\\', StringComparison.Ordinal)
        && path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not "..");

    public static void RequireUnder(string path, string folder, string parameter)
    {
        ArgumentNullException.ThrowIfNull(path, parameter);
        if (!IsUnder(path, folder))
            throw new ArgumentException($"'{path}' is not a file under {folder}.", parameter);
    }

    /// <summary>Checks an append batch and copies it, so a caller changing its list can't slip a path past the check.</summary>
    public static KeyValuePair<string, ReadOnlyMemory<byte>>[] CheckAppend(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, string parameter)
    {
        ArgumentNullException.ThrowIfNull(files, parameter);
        KeyValuePair<string, ReadOnlyMemory<byte>>[] copy = [.. files];
        if (copy.Length > AppendLimits.MaxFiles)
            throw new ArgumentException($"At most {AppendLimits.MaxFiles} files per append; got {copy.Length}.", parameter);

        HashSet<string> seen = new(StringComparer.Ordinal);
        long bytes = 0;
        foreach (KeyValuePair<string, ReadOnlyMemory<byte>> file in copy)
        {
            ArgumentNullException.ThrowIfNull(file.Key, parameter);
            if (IsUnder(file.Key, HistoryPaths.Changes))
            {
                RequireChangeShape(file.Key, parameter);
            }
            else
            {
                if (!IsUnder(file.Key, HistoryPaths.Runs))
                    throw new ArgumentException($"'{file.Key}' is not a file under {HistoryPaths.Runs} or {HistoryPaths.Changes}.", parameter);

                // Run files are flat (Spec 006 §5.4). A nested path could cross an existing run file
                // (runs/a vs runs/a/b.json), and git would replace that file with a folder: an append
                // must never delete a run (Spec 026 §6.6).
                if (file.Key.IndexOf('/', HistoryPaths.Runs.Length) >= 0)
                    throw new ArgumentException($"'{file.Key}' is in a folder under {HistoryPaths.Runs}; run files are flat.", parameter);
            }

            if (!seen.Add(file.Key))
                throw new ArgumentException($"'{file.Key}' appears twice in one append.", parameter);
            bytes += file.Value.Length;
        }

        if (bytes > AppendLimits.MaxBytes)
            throw new ArgumentException($"At most {AppendLimits.MaxBytes} bytes per append; got {bytes}.", parameter);

        return copy;
    }

    // Change files sit exactly one shard folder deep, changes/<xx>/<name> with xx two lowercase hex
    // characters (Spec 083 §5.4), so no append can turn an existing file into a folder or the reverse.
    private static void RequireChangeShape(string path, string parameter)
    {
        string[] segments = path[HistoryPaths.Changes.Length..].Split('/');
        bool shard = segments.Length == 2
            && segments[0].Length == 2
            && segments[0].All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
        if (!shard)
            throw new ArgumentException($"'{path}' is not changes/<xx>/<name>, xx two lowercase hex characters.", parameter);
    }

    /// <summary>Checks compaction changes (Spec 006 §11) and copies them.</summary>
    public static KeyValuePair<string, ReadOnlyMemory<byte>?>[] CheckCompaction(
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes, string parameter)
    {
        ArgumentNullException.ThrowIfNull(changes, parameter);
        KeyValuePair<string, ReadOnlyMemory<byte>?>[] copy = [.. changes];
        foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in copy)
        {
            // A compaction deletes the run files retention prunes and the change files it folds (Spec 083 §5.4).
            if (change.Value is null && (IsUnder(change.Key, HistoryPaths.Runs) || IsUnder(change.Key, HistoryPaths.Changes)))
                continue;

            RequireUnder(change.Key, Stats, parameter);
        }

        return copy;
    }
}
