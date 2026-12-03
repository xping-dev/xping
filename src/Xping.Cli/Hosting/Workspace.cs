// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Git;

namespace Xping.Cli.Hosting;

/// <summary>Where the command runs: the current directory and the git repository around it.</summary>
/// <remarks>A seam so an in-process test decides the repo instead of inheriting the test runner's.</remarks>
internal interface IWorkspace
{
    /// <summary>Gets the current directory.</summary>
    string CurrentDirectory { get; }

    /// <summary>The repo root (<c>git rev-parse --show-toplevel</c>); null outside a git repo.</summary>
    /// <exception cref="WorkspaceException">git can't be run, or fails for a reason other than "not a git repository".</exception>
    string? FindRepoRoot();

    /// <summary>Repo-relative tracked paths that could be config files (<c>git ls-files</c>), <c>/</c> separators.</summary>
    /// <param name="repoRoot">The repo root.</param>
    /// <exception cref="WorkspaceException">git can't be run, or fails.</exception>
    IReadOnlyList<string> TrackedConfigFiles(string repoRoot);
}

/// <summary>git couldn't tell where the repo is or what it tracks.</summary>
internal sealed class WorkspaceException : Exception
{
    public WorkspaceException()
    {
    }

    public WorkspaceException(string message)
        : base(message)
    {
    }

    public WorkspaceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Runs git in the process's current directory, through <see cref="GitRunner"/> (Spec 011 §9).</summary>
internal sealed class GitWorkspace : IWorkspace
{
    private readonly GitRunner _git;
    private readonly string? _currentDirectory;

    public GitWorkspace()
        : this(new GitRunner(), null)
    {
    }

    /// <param name="git">The runner.</param>
    /// <param name="currentDirectory">Where git runs; null: the process's current directory.</param>
    internal GitWorkspace(GitRunner git, string? currentDirectory)
    {
        _git = git;
        _currentDirectory = currentDirectory;
    }

    public string CurrentDirectory => _currentDirectory ?? Environment.CurrentDirectory;

    public string? FindRepoRoot()
    {
        GitResult result = RunGit(CurrentDirectory, ["rev-parse", "--show-toplevel"]);

        // Only a real "no repo here" falls back to the current directory (Spec 005 §3). Any other
        // failure (say, "detected dubious ownership" in a container job) would silently swap the
        // repo's policy for the defaults.
        if (result.ExitCode != 0)
        {
            return IsOutsideRepository(result.Error)
                ? null
                : throw new WorkspaceException(Describe("git rev-parse --show-toplevel", result));
        }

        string root = result.FirstLine;
        return root.Length == 0
            ? throw new WorkspaceException("git rev-parse --show-toplevel printed no repo root")
            : Path.GetFullPath(root);
    }

    public IReadOnlyList<string> TrackedConfigFiles(string repoRoot)
    {
        // Narrowed by pathspec so a large monorepo doesn't stream every path; -z so git doesn't
        // quote unusual names.
        GitResult result = RunGit(repoRoot, ["ls-files", "-z", "--", ":(glob)**/.xping.yml", ":(glob)**/.xping.yaml"]);
        return result.ExitCode == 0
            ? result.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            : throw new WorkspaceException(Describe("git ls-files", result));
    }

    /// <summary>Whether git's stderr says there is no repository here (read with <c>LC_ALL=C</c>).</summary>
    internal static bool IsOutsideRepository(string error) =>
        error.Contains("not a git repository", StringComparison.Ordinal);

    private static string Describe(string command, GitResult result)
    {
        string message = result.Error.Trim();
        return message.Length == 0
            ? $"{command} failed with exit code {result.ExitCode}"
            : $"{command} failed with exit code {result.ExitCode}: {message}";
    }

    private GitResult RunGit(string directory, IReadOnlyList<string> args)
    {
        try
        {
            // GitRunner runs under LC_ALL=C, so "not a git repository" can be told apart from other failures.
            return _git.Run(directory, args, CancellationToken.None);
        }
        catch (GitException ex)
        {
            // Without git there is no telling whether this is a repo, so the root config can't be found.
            throw new WorkspaceException(ex.Message, ex);
        }
    }
}
