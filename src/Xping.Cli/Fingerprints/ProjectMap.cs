// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Cli.Fingerprints;

/// <summary>A C# project (Spec 042 §7.1).</summary>
/// <param name="Directory">The project directory, repo-relative with <c>/</c>; empty for the repo root.</param>
/// <param name="File">The <c>.csproj</c>, repo-relative with <c>/</c>.</param>
internal sealed record Project(string Directory, string File)
{
    /// <summary>Whether a repo-relative path lies under the project directory.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it does.</returns>
    public bool Contains(string path) =>
        Directory.Length == 0 || path.StartsWith(Directory + "/", StringComparison.Ordinal);
}

/// <summary>
/// Maps a file to its project by walking up the directories on disk to the repo root (Spec 042 §7.1).
/// Each directory is listed once.
/// </summary>
internal sealed class ProjectMap
{
    private readonly string _repoRoot;
    private readonly Dictionary<string, DirectoryEntry> _directories = new(StringComparer.Ordinal);

    /// <param name="repoRoot">The repository's top-level folder.</param>
    public ProjectMap(string repoRoot)
    {
        ArgumentNullException.ThrowIfNull(repoRoot);
        _repoRoot = repoRoot;
    }

    /// <summary>
    /// The project of a file: the first directory up from it that holds a <c>*.csproj</c>. None when
    /// that directory holds more than one, when a <c>*.shproj</c> or <c>*.projitems</c> is met first,
    /// or when no directory up to the root holds one.
    /// </summary>
    /// <param name="path">The file, repo-relative with <c>/</c>.</param>
    /// <returns>The project, or null.</returns>
    public Project? ProjectOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        foreach (string directory in Ancestors(path))
        {
            DirectoryEntry entry = Entry(directory);

            // A shared project's files compile into other projects.
            if (entry.Shared)
                return null;
            if (entry.Projects.Count > 1)
                return null;
            if (entry.Projects.Count == 1)
                return new Project(directory, Join(directory, entry.Projects[0]));
        }

        return null;
    }

    /// <summary>
    /// The nearest directory up from a file that holds any <c>*.csproj</c>: the project whose files it
    /// counts among (§7.2), so a nested project's files are its own.
    /// </summary>
    /// <param name="path">The file, repo-relative with <c>/</c>.</param>
    /// <returns>The directory, repo-relative; null when none holds one.</returns>
    public string? OwnerDirectory(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        foreach (string directory in Ancestors(path))
        {
            if (Entry(directory).Projects.Count > 0)
                return directory;
        }

        return null;
    }

    private static IEnumerable<string> Ancestors(string path)
    {
        int slash = path.LastIndexOf('/');
        while (slash > 0)
        {
            string directory = path[..slash];
            yield return directory;
            slash = directory.LastIndexOf('/');
        }

        yield return string.Empty;
    }

    private static string Join(string directory, string name) => directory.Length == 0 ? name : directory + "/" + name;

    private DirectoryEntry Entry(string directory)
    {
        if (_directories.TryGetValue(directory, out DirectoryEntry? entry))
            return entry;

        List<string> projects = [];
        bool shared = false;
        try
        {
            string full = directory.Length == 0 ? _repoRoot : Path.Combine(_repoRoot, directory);
            foreach (string file in System.IO.Directory.EnumerateFiles(full))
            {
                string name = Path.GetFileName(file);

                // By extension, not by the search pattern: on Windows `*.csproj` also matches longer extensions.
                if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    projects.Add(name);
                else if (name.EndsWith(".shproj", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".projitems", StringComparison.OrdinalIgnoreCase))
                    shared = true;
            }
        }
        catch (IOException)
        {
            // A directory that can't be listed holds no project.
        }
        catch (UnauthorizedAccessException)
        {
            // A directory that can't be listed holds no project.
        }

        projects.Sort(StringComparer.Ordinal);
        entry = new DirectoryEntry(projects, shared);
        _directories[directory] = entry;
        return entry;
    }

    private sealed record DirectoryEntry(IReadOnlyList<string> Projects, bool Shared);
}
