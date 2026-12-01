// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.ComponentModel;
using System.Diagnostics;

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

/// <summary>Runs git in the process's current directory.</summary>
/// <remarks>TODO(spec): Spec 011 may absorb this into a shared git helper.</remarks>
internal sealed class GitWorkspace : IWorkspace
{
    public string CurrentDirectory => Environment.CurrentDirectory;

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

        string root = result.Output.TrimEnd('\r', '\n');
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
            ? result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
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

    private static GitResult RunGit(string workingDirectory, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        // English messages, so "not a git repository" can be told apart from other failures.
        start.Environment["LC_ALL"] = "C";
        start.Environment["LANGUAGE"] = "C";
        foreach (string arg in args)
            start.ArgumentList.Add(arg);

        try
        {
            using Process process = Process.Start(start)!;

            // Both streams are drained so neither pipe fills and stalls git.
            Task<string> error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            string errorText = error.GetAwaiter().GetResult();
            process.WaitForExit();
            return new GitResult(process.ExitCode, output, errorText);
        }
        catch (Win32Exception ex)
        {
            // Without git there is no telling whether this is a repo, so the root config can't be found.
            throw new WorkspaceException($"git could not be run: {ex.Message}", ex);
        }
    }

    private readonly record struct GitResult(int ExitCode, string Output, string Error);
}
