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
    string? FindRepoRoot();

    /// <summary>Repo-relative tracked paths that could be config files (<c>git ls-files</c>), <c>/</c> separators.</summary>
    /// <param name="repoRoot">The repo root.</param>
    IReadOnlyList<string> TrackedConfigFiles(string repoRoot);
}

/// <summary>Runs git in the process's current directory.</summary>
/// <remarks>TODO(spec): Spec 011 may absorb this into a shared git helper.</remarks>
internal sealed class GitWorkspace : IWorkspace
{
    public string CurrentDirectory => Environment.CurrentDirectory;

    public string? FindRepoRoot()
    {
        string? output = RunGit(CurrentDirectory, ["rev-parse", "--show-toplevel"]);
        string? root = output?.TrimEnd('\r', '\n');
        return string.IsNullOrEmpty(root) ? null : Path.GetFullPath(root);
    }

    public IReadOnlyList<string> TrackedConfigFiles(string repoRoot)
    {
        // Narrowed by pathspec so a large monorepo doesn't stream every path; -z so git doesn't
        // quote unusual names.
        string? output = RunGit(repoRoot, ["ls-files", "-z", "--", ":(glob)**/.xping.yml", ":(glob)**/.xping.yaml"]);
        return output is null ? [] : output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    // Null when git is missing or fails: outside a repo (or without git) there is no repo root and
    // no ignored-file check (Spec 005 §3).
    private static string? RunGit(string workingDirectory, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);

        try
        {
            using Process process = Process.Start(start)!;

            // Both streams are drained so neither pipe fills and stalls git.
            Task<string> error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            error.GetAwaiter().GetResult();
            process.WaitForExit();
            return process.ExitCode == 0 ? output : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
