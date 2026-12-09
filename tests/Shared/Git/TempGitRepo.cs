// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Git;

namespace Xping.Testing;

/// <summary>
/// A throwaway git repository in a temp folder (Spec 011 §14). Commands run through
/// <see cref="GitRunner"/> with the user's and the system's config shut out, a fixed identity and
/// fixed dates, so every test sees the same repo whatever the machine. Remotes are <c>file://</c>
/// URLs: no network.
/// </summary>
internal sealed class TempGitRepo : IDisposable
{
    private static readonly GitRunner Git = new();

    // Stands in for ~/.gitconfig, so a developer's own settings never reach the test repos.
    private static readonly Lazy<string> EmptyGlobalConfig = new(() =>
    {
        string path = Path.Combine(Path.GetTempPath(), "xping-empty-" + Guid.NewGuid().ToString("N")[..12] + ".gitconfig");
        File.WriteAllText(path, string.Empty);
        return path;
    });

    private static readonly TimeSpan SetupTimeout = TimeSpan.FromMinutes(5);

    private readonly GitRunOptions _options;

    private TempGitRepo(string root)
    {
        Root = root;
        _options = new GitRunOptions
        {
            // GitRunner's 30 s is for a real repository. A test that stages a thousand files can
            // take longer than that on a Windows runner, and only the setup would fail.
            Timeout = SetupTimeout,
            Environment = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_CONFIG_GLOBAL"] = EmptyGlobalConfig.Value,
                ["GIT_CONFIG_NOSYSTEM"] = "1",
                ["GIT_AUTHOR_NAME"] = "Ada Author",
                ["GIT_AUTHOR_EMAIL"] = "ada@example.com",
                ["GIT_COMMITTER_NAME"] = "Cy Committer",
                ["GIT_COMMITTER_EMAIL"] = "cy@example.com",
                ["GIT_AUTHOR_DATE"] = "2026-01-01T00:00:00Z",
                ["GIT_COMMITTER_DATE"] = "2026-01-01T00:00:00Z",
            },
            Config =
            [
                new("init.defaultBranch", "main"),
                new("commit.gpgsign", "false"),
                new("core.autocrlf", "false"),
                new("protocol.file.allow", "always"),

                // A throwaway repo needs no durability. Without this, git syncs every loose object
                // to disk, which made staging a thousand files exceed the timeout on Windows.
                new("core.fsync", "none"),
            ],
        };
    }

    /// <summary>The repo's root folder.</summary>
    public string Root { get; }

    /// <summary>The repo as a <c>file://</c> URL, so clones of it can be shallow.</summary>
    public string Url => new Uri(Root).AbsoluteUri;

    /// <summary>A new repo on <c>main</c> that serves any commit by SHA, as GitHub and GitLab do.</summary>
    public static TempGitRepo Init()
    {
        string root = Path.Combine(Path.GetTempPath(), "xping-git-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(root);
        TempGitRepo repo = new(Path.GetFullPath(root));
        repo.Run("init", "-q");
        repo.Run("config", "uploadpack.allowReachableSHA1InWant", "true");
        repo.Run("config", "uploadpack.allowAnySHA1InWant", "true");
        return repo;
    }

    /// <summary>A new empty repo whose <c>origin</c> is <paramref name="origin"/>; fetch into it to clone.</summary>
    public static TempGitRepo EmptyCloneOf(TempGitRepo origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        TempGitRepo clone = Init();
        clone.Run("remote", "add", "origin", origin.Url);
        return clone;
    }

    /// <summary>A clone of <paramref name="sha"/> at depth <paramref name="depth"/>, HEAD detached at it.</summary>
    public static TempGitRepo ShallowCloneOf(TempGitRepo origin, string sha, int depth = 1)
    {
        TempGitRepo clone = EmptyCloneOf(origin);
        clone.Run("fetch", "-q", "--no-tags", string.Create(CultureInfo.InvariantCulture, $"--depth={depth}"), "origin", sha);
        clone.Run("checkout", "-q", "--detach", sha);
        return clone;
    }

    /// <summary>Runs git and returns its first output line; throws when git fails.</summary>
    public string Run(params string[] args) => Run(null, args);

    /// <summary>Runs git with <paramref name="input"/> on stdin and returns its first output line; throws when git fails.</summary>
    public string Run(byte[]? input, params string[] args)
    {
        GitResult result = TryRun(input, args);
        return result.Succeeded
            ? result.FirstLine
            : throw new InvalidOperationException($"git {string.Join(' ', args)} failed ({result.ExitCode}): {result.Error}");
    }

    /// <summary>Runs git and returns what it printed.</summary>
    public GitResult TryRun(byte[]? input, params string[] args) =>
        Git.Run(Root, args, _options with { Input = input }, CancellationToken.None);

    /// <summary>Writes a file (UTF-8, no BOM), creating its folder.</summary>
    public void Write(string path, string text) => WriteBytes(path, Encoding.UTF8.GetBytes(text));

    /// <summary>Writes a file's bytes, creating its folder.</summary>
    public void WriteBytes(string path, byte[] bytes)
    {
        string full = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }

    /// <summary>Stages everything and commits; returns the new commit's SHA.</summary>
    public string Commit(string message)
    {
        Run("add", "-A");
        Run("commit", "-q", "--allow-empty", "--no-verify", "-m", message);
        return Head();
    }

    /// <summary>Writes the files and commits them; returns the new commit's SHA.</summary>
    public string Commit(string message, params (string Path, string Text)[] files)
    {
        foreach ((string path, string text) in files)
            Write(path, text);
        return Commit(message);
    }

    /// <summary>The SHA of <c>HEAD</c>.</summary>
    public string Head() => Run("rev-parse", "HEAD");

    /// <summary>
    /// Appends <paramref name="count"/> commits to <paramref name="branch"/>, starting from
    /// <paramref name="from"/>, in one <c>git fast-import</c>: each writes <paramref name="file"/>.
    /// Returns the branch's new tip.
    /// </summary>
    public string Chain(string branch, string from, int count, string file = "chain.txt")
    {
        StringBuilder script = new();
        for (int i = 1; i <= count; i++)
        {
            string message = string.Create(CultureInfo.InvariantCulture, $"{branch} commit {i}\n");
            string content = string.Create(CultureInfo.InvariantCulture, $"{branch} {i}\n");
            script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/{branch}\n");
            script.Append("committer Cy Committer <cy@example.com> 1767225600 +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data {Encoding.UTF8.GetByteCount(message)}\n{message}");
            if (i == 1)
                script.Append(CultureInfo.InvariantCulture, $"from {from}\n");
            script.Append(CultureInfo.InvariantCulture, $"M 100644 inline {file}\ndata {Encoding.UTF8.GetByteCount(content)}\n{content}\n");
        }

        Run(Encoding.UTF8.GetBytes(script.ToString()), "fast-import", "--quiet");
        return Run("rev-parse", "refs/heads/" + branch);
    }

    /// <summary>
    /// Builds the commit a provider makes for a PR (<c>refs/pull/1/merge</c>): <paramref name="target"/>
    /// merged with <paramref name="prHead"/>, first parent the target. Leaves HEAD where it was.
    /// </summary>
    public string ProviderMerge(string target, string prHead)
    {
        string before = Run("rev-parse", "--abbrev-ref", "HEAD");
        Run("checkout", "-q", "--detach", target);
        Run("merge", "-q", "--no-ff", "--no-edit", "-m", "Merge pull request #1", prHead);
        string merge = Head();
        Run("update-ref", "refs/pull/1/merge", merge);
        Run("checkout", "-q", before);
        return merge;
    }

    /// <summary>Whether the repo is shallow.</summary>
    public bool IsShallow() => Run("rev-parse", "--is-shallow-repository") == "true";

    /// <summary>Whether the repo has the commit.</summary>
    public bool Has(string sha) => TryRun(null, "cat-file", "-e", sha + "^{commit}").Succeeded;

    public void Dispose()
    {
        try
        {
            // git writes its objects read-only, which Windows refuses to delete.
            foreach (string file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder left behind is harmless.
        }
        catch (UnauthorizedAccessException)
        {
            // A temp folder left behind is harmless.
        }
    }
}
