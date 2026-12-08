// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Git;
using Xping.History.Serialization;

namespace Xping.History.Tests.Git;

/// <summary>
/// A throwaway bare repository standing in for the customer's repo (Spec 026 §12): serves filters
/// and any blob by ID, and refuses force pushes and deletes as a protected branch does.
/// </summary>
internal sealed class HistoryRemote : IDisposable
{
    public const string Ref = "xping-history";

    private static readonly GitRunner Git = new();

    private HistoryRemote(string folder)
    {
        Folder = folder;
        Root = Path.Combine(folder, "history.git");
    }

    /// <summary>The folder holding the repo; <c>git http-backend</c>'s project root.</summary>
    public string Folder { get; }

    /// <summary>The bare repo.</summary>
    public string Root { get; }

    public Uri Url => new(Root);

    public const string RefName = "refs/heads/" + Ref;

    public static HistoryRemote Create(bool allowFilter = true, bool allowAnyId = true)
    {
        string folder = Path.Combine(Path.GetTempPath(), "xping-remote-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        HistoryRemote remote = new(Path.GetFullPath(folder));
        RunIn(folder, "init", "--bare", "-q", remote.Root);
        remote.Config("uploadpack.allowFilter", allowFilter ? "true" : "false");
        remote.Config("uploadpack.allowAnySHA1InWant", allowAnyId ? "true" : "false");
        remote.Config("uploadpack.allowReachableSHA1InWant", allowAnyId ? "true" : "false");
        remote.Config("receive.denyNonFastForwards", "true");
        remote.Config("receive.denyDeletes", "true");
        remote.Config("receive.advertisePushOptions", "true");
        remote.Config("http.receivepack", "true");
        return remote;
    }

    public void Config(string key, string value) => RunIn(Root, "config", key, value);

    public string Run(params string[] args) => RunIn(Root, args);

    public GitResult TryRun(byte[]? input, params string[] args) =>
        Git.Run(Root, args, Options() with { Input = input }, CancellationToken.None);

    public string? Tip()
    {
        GitResult tip = TryRun(null, "rev-parse", "--verify", "--quiet", RefName);
        return tip.Succeeded ? tip.FirstLine : null;
    }

    public int Commits() => Tip() is null ? 0 : int.Parse(Run("rev-list", "--count", RefName), CultureInfo.InvariantCulture);

    public string[] Messages() => [.. TextOf("log", "--format=%s", RefName).Split('\n', StringSplitOptions.RemoveEmptyEntries)];

    public string[] Files() => [.. TextOf("ls-tree", "-r", "--name-only", RefName).Split('\n', StringSplitOptions.RemoveEmptyEntries)];

    public string? Text(string path)
    {
        GitResult blob = TryRun(null, "cat-file", "blob", $"{RefName}:{path}");
        return blob.Succeeded ? blob.OutputText : null;
    }

    public string BlobId(string path) => Run("rev-parse", $"{RefName}:{path}");

    public string TextOf(params string[] args)
    {
        GitResult result = TryRun(null, args);
        return result.Succeeded ? result.OutputText : throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {result.Error}");
    }

    /// <summary>Commits <paramref name="files"/> onto the ref (an orphan when it doesn't exist); null content deletes.</summary>
    public string Seed(params (string Path, string? Text)[] files) =>
        SeedEntries([.. files.Select(f => (f.Path, f.Text is null ? null : Encoding.UTF8.GetBytes(f.Text), "100644"))]);

    /// <summary>A history with a valid <c>meta.json</c> and <paramref name="files"/>.</summary>
    public string SeedHistory(params (string Path, string? Text)[] files) =>
        SeedEntries([(HistoryPaths.Meta, HistoryJson.Write(HistoryModels.Meta()), "100644"), .. files.Select(f => (f.Path, f.Text is null ? null : Encoding.UTF8.GetBytes(f.Text), "100644"))]);

    public string SeedEntries(IReadOnlyList<(string Path, byte[]? Content, string Mode)> entries)
    {
        using MemoryStream script = new();
        void Write(string text) => script.Write(Encoding.UTF8.GetBytes(text));

        const string message = "seed\n";
        Write($"commit {RefName}\ncommitter Seed <seed@example.com> 1767225600 +0000\ndata {message.Length}\n{message}");
        if (Tip() is { } tip)
            Write($"from {tip}\n");
        foreach ((string path, byte[]? content, string mode) in entries)
        {
            if (content is null)
            {
                Write($"D {path}\n");
            }
            else if (mode == "160000")
            {
                Write($"M 160000 {Encoding.UTF8.GetString(content)} {path}\n");
            }
            else
            {
                Write(string.Create(CultureInfo.InvariantCulture, $"M {mode} inline {path}\ndata {content.Length}\n"));
                script.Write(content);
                Write("\n");
            }
        }

        Write("\n");
        GitResult imported = TryRun(script.ToArray(), "fast-import", "--quiet");
        return imported.Succeeded ? Tip()! : throw new InvalidOperationException("fast-import failed: " + imported.Error);
    }

    /// <summary>Installs a server-side hook (a shell script).</summary>
    public void Hook(string name, string script)
    {
        string path = Path.Combine(Root, "hooks", name);
        File.WriteAllText(path, "#!/bin/sh\n" + script + "\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose() => TestFolders.Delete(Folder);

    private static string RunIn(string directory, params string[] args)
    {
        GitResult result = Git.Run(directory, args, Options(), CancellationToken.None);
        return result.Succeeded ? result.FirstLine : throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {result.Error}");
    }

    private static GitRunOptions Options() => new()
    {
        Environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = TestFolders.EmptyConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        },
    };
}

internal static class TestFolders
{
    private static readonly Lazy<string> Empty = new(() =>
    {
        string path = Path.Combine(Path.GetTempPath(), "xping-empty-" + Guid.NewGuid().ToString("N")[..12] + ".gitconfig");
        File.WriteAllText(path, string.Empty);
        return path;
    });

    public static string EmptyConfig => Empty.Value;

    public static string Create(string prefix)
    {
        string folder = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        return Path.GetFullPath(folder);
    }

    public static void Delete(string folder)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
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
