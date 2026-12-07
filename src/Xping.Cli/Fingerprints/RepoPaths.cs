// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Cli.Fingerprints;

/// <summary>A path given on the command line, placed in the repository (Spec 042 §3).</summary>
/// <param name="Given">As typed.</param>
/// <param name="Path">Repo-relative with <c>/</c>; empty for the repository root.</param>
/// <param name="IsDirectory">Whether it names a directory.</param>
internal sealed record GivenPath(string Given, string Path, bool IsDirectory)
{
    /// <summary>Whether a repo-relative file path is this file or lies under this directory.</summary>
    /// <param name="file">The file's path.</param>
    /// <param name="comparison">Ordinal, or ignoring case on a case-insensitive file system.</param>
    /// <returns>True when it does.</returns>
    public bool Covers(string file, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!IsDirectory)
            return string.Equals(file, Path, comparison);
        return Path.Length == 0 || file.StartsWith(Path + "/", comparison);
    }
}

/// <summary>Places given paths in the repository, comparing real paths (Spec 042 §3).</summary>
internal static class RepoPaths
{
    /// <summary>
    /// Resolves <paramref name="given"/> against <paramref name="currentDirectory"/>, follows every
    /// symlink on the way, and makes it relative to the real <paramref name="repoRoot"/>.
    /// </summary>
    /// <param name="repoRoot">The repository's top-level folder.</param>
    /// <param name="currentDirectory">Where relative paths start.</param>
    /// <param name="given">The path as typed.</param>
    /// <param name="comparison">How the file system compares names.</param>
    /// <returns>The placed path; null when it lies outside the repository.</returns>
    public static GivenPath? Place(string repoRoot, string currentDirectory, string given, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(given);
        string root = RealPath(repoRoot);
        string full = RealPath(System.IO.Path.GetFullPath(given, currentDirectory));
        bool isDirectory = Directory.Exists(full);

        if (string.Equals(full, root, comparison))
            return new GivenPath(given, string.Empty, IsDirectory: true);

        string prefix = root.EndsWith(System.IO.Path.DirectorySeparatorChar) ? root : root + System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, comparison))
            return null;

        string relative = full[prefix.Length..].Replace(System.IO.Path.DirectorySeparatorChar, '/').TrimEnd('/');
        return new GivenPath(given, relative, isDirectory);
    }

    /// <summary>
    /// Whether the file system holding <paramref name="directory"/> ignores case: the same directory
    /// is found under its name with the case of its letters swapped.
    /// </summary>
    /// <param name="directory">An existing directory with at least one letter in its path.</param>
    /// <returns>True when names are compared ignoring case.</returns>
    public static bool IgnoresCase(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        string swapped = new([.. directory.Select(c => char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c))]);
        return !string.Equals(swapped, directory, StringComparison.Ordinal) && Directory.Exists(swapped);
    }

    /// <summary>The full path with every symlink along it followed, as far as it exists.</summary>
    /// <param name="path">A full path.</param>
    /// <returns>The real path, without a trailing separator (but for a root).</returns>
    public static string RealPath(string path) => RealPath(path, 0);

    // depth: links followed so far; a cycle of links stops rather than looping.
    private static string RealPath(string path, int depth)
    {
        string full = System.IO.Path.GetFullPath(path);
        string? root = System.IO.Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root))
            return full;

        string current = root;
        string[] parts = full[root.Length..].Split(
            [System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            string next = System.IO.Path.Combine(current, part);

            // The target may hold links of its own, so it is resolved whole.
            if (depth < 32 && LinkTarget(next) is { } target)
                next = RealPath(System.IO.Path.GetFullPath(target, current), depth + 1);
            current = next;
        }

        return current.Length > root.Length ? current.TrimEnd(System.IO.Path.DirectorySeparatorChar) : current;
    }

    private static string? LinkTarget(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            return info.LinkTarget;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
