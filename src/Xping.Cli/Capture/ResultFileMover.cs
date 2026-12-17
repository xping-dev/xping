// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Cli.Capture;

/// <summary>
/// The result files that existed when a run started, so "written during a run" (Spec 080 §2) leaves
/// out an earlier run's files, even one written a second before.
/// </summary>
internal sealed class FileSnapshot
{
    // Coarse file system clocks (FAT, some network shares) round write times down.
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(2);

    private readonly Dictionary<string, (long Length, DateTime Written)> _files;

    private FileSnapshot(DateTime start, Dictionary<string, (long, DateTime)> files)
    {
        Start = start;
        _files = files;
    }

    /// <summary>When the run started, by the file system's clock.</summary>
    public DateTime Start { get; }

    /// <summary>Takes the snapshot.</summary>
    /// <param name="start">Now, by the file system's clock.</param>
    /// <param name="paths">The result paths that exist now.</param>
    /// <returns>The snapshot.</returns>
    public static FileSnapshot Take(DateTime start, IEnumerable<string> paths)
    {
        Dictionary<string, (long, DateTime)> files = new(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            FileInfo info = new(path);
            if (info.Exists)
                files[info.FullName] = (info.Length, info.LastWriteTimeUtc);
        }

        return new FileSnapshot(start, files);
    }

    /// <summary>Whether a file was written during the run.</summary>
    /// <param name="path">The file.</param>
    /// <returns>True when its write time is at or after the start, less the slack, and it changed since the snapshot.</returns>
    public bool WrittenDuring(string path)
    {
        FileInfo info = new(path);
        if (!info.Exists || info.LastWriteTimeUtc < Start - Slack)
            return false;
        return !_files.TryGetValue(info.FullName, out (long Length, DateTime Written) before)
            || before.Length != info.Length
            || before.Written != info.LastWriteTimeUtc;
    }
}

/// <summary>
/// Moves result files aside and back, for a re-run template that writes where the first run did
/// (Spec 080 §4.5 step 3), so a re-run never overwrites, and no glob reads, the first run's files.
/// </summary>
internal sealed class ResultFileMover
{
    private readonly List<(string Original, string Moved)> _firstRun = [];

    /// <summary>Whether a file couldn't be moved back, so its only copy is in the temp folder.</summary>
    public bool RestoreFailed { get; private set; }

    /// <summary>Moves files under <paramref name="target"/>, keeping their paths below <paramref name="root"/>.</summary>
    /// <param name="files">The files.</param>
    /// <param name="target">The folder they go to.</param>
    /// <param name="root">The repository root: paths below it are kept.</param>
    /// <param name="problems">Gets a line per file that couldn't be moved.</param>
    /// <returns>Each file moved, with where it went.</returns>
    public static List<(string Original, string Moved)> MoveAside(
        IEnumerable<string> files, string target, string root, ICollection<string> problems)
    {
        List<(string, string)> moved = [];
        int n = 0;
        foreach (string file in files)
        {
            string relative = Path.GetRelativePath(root, file);
            if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                relative = Path.Combine("outside", (++n).ToString(System.Globalization.CultureInfo.InvariantCulture), Path.GetFileName(file));
            string destination = Path.Combine(target, relative);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Move(file, destination, overwrite: true);
                moved.Add((file, destination));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{file}: {ex.Message}");
            }
        }

        return moved;
    }

    /// <summary>Moves the first run's files aside (before the first in-place invocation).</summary>
    /// <param name="files">The first run's result files.</param>
    /// <param name="target">The temp folder's <c>first-run/</c>.</param>
    /// <param name="root">The repository root.</param>
    /// <param name="problems">Gets a line per file that couldn't be moved.</param>
    public void SaveFirstRun(IEnumerable<string> files, string target, string root, ICollection<string> problems) =>
        _firstRun.AddRange(MoveAside(files, target, root, problems));

    /// <summary>
    /// Moves the first run's files back. A file at a target path (a re-run wrote it, and it couldn't be
    /// moved aside) goes to <paramref name="displaced"/> first, so the first run's file always ends up there.
    /// </summary>
    /// <param name="displaced">Where a file in the way goes.</param>
    /// <param name="problems">Gets a line per file that couldn't be moved back.</param>
    public void RestoreFirstRun(string displaced, ICollection<string> problems)
    {
        foreach ((string original, string moved) in _firstRun)
        {
            try
            {
                if (File.Exists(original))
                {
                    string aside = Path.Combine(displaced, Guid.NewGuid().ToString("N"), Path.GetFileName(original));
                    Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
                    File.Move(original, aside);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                File.Move(moved, original);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RestoreFailed = true;
                problems.Add($"{original} (kept at {moved}): {ex.Message}");
            }
        }

        _firstRun.Clear();
    }
}
