// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Git;

namespace Xping.Cli.Check;

/// <summary>
/// When the local copy of the base was last fetched (Spec 039 §7.1): the base ref's newest reflog
/// entry, or a <c>FETCH_HEAD</c> that lists its branch from its remote, whichever is later.
/// </summary>
internal static class BaseFreshness
{
    private const string RemotesPrefix = "refs/remotes/";

    /// <summary>Reads the time; never fetches.</summary>
    /// <param name="git">Runs the local git calls.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="baseInput"><c>--base</c> as given, or <c>origin/&lt;default&gt;</c>.</param>
    /// <param name="ct">Cancels the git calls.</param>
    /// <returns>UTC to the second; null when the input isn't a remote-tracking ref or git records no time.</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public static DateTimeOffset? Read(GitRunner git, string repoRoot, string baseInput, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(git);
        try
        {
            return ReadOrThrow(git, repoRoot, baseInput, ct);
        }
#pragma warning disable CA1031 // §4.2: a failure leaves fetchedAt out; it never stops the check.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static DateTimeOffset? ReadOrThrow(GitRunner git, string repoRoot, string baseInput, CancellationToken ct)
    {
        // Without --verify git echoes --end-of-options as a line of its own.
        GitResult full = git.Run(repoRoot, ["rev-parse", "--verify", "--quiet", "--symbolic-full-name", "--end-of-options", baseInput], ct);
        string fullRef = full.Succeeded ? full.FirstLine : string.Empty;
        if (!fullRef.StartsWith(RemotesPrefix, StringComparison.Ordinal) || fullRef.Length == RemotesPrefix.Length)
            return null;

        (string Remote, string Branch)? mapping = Mapping(git, repoRoot, fullRef[RemotesPrefix.Length..], ct);

        DateTimeOffset? reflog = Later(NewestEntry(git, repoRoot, fullRef, ct), CloneEntry(git, repoRoot, fullRef, mapping?.Remote, ct));
        DateTimeOffset? fetchHead = mapping is { } m && DefaultRefspec(git, repoRoot, m.Remote, ct)
            ? FetchHeadTime(git, repoRoot, m.Remote, m.Branch, ct)
            : null;

        return Later(reflog, fetchHead) is { } time
            ? new DateTimeOffset(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero)
            : null;
    }

    // A fetch, pull or push that moves the ref writes an entry (core.logAllRefUpdates).
    private static DateTimeOffset? NewestEntry(GitRunner git, string repoRoot, string fullRef, CancellationToken ct)
    {
        GitResult entry = git.Run(repoRoot, ["reflog", "show", "-n", "1", "--date=unix", "--format=%gd", fullRef], ct);
        return entry.Succeeded ? SelectorTime(entry.FirstLine) : null;
    }

    // git clone logs only <remote>/HEAD. Its other entries (git remote set-head) move nothing.
    private static DateTimeOffset? CloneEntry(GitRunner git, string repoRoot, string fullRef, string? remote, CancellationToken ct)
    {
        if (remote is null)
            return null;

        string head = RemotesPrefix + remote + "/HEAD";
        if (string.Equals(head, fullRef, StringComparison.Ordinal))
            return null;

        GitResult target = git.Run(repoRoot, ["symbolic-ref", "--quiet", head], ct);
        if (!target.Succeeded || !string.Equals(target.FirstLine, fullRef, StringComparison.Ordinal))
            return null;

        GitResult log = git.Run(repoRoot, ["reflog", "show", "--date=unix", "--format=%gd%x00%gs", head], ct);
        if (!log.Succeeded)
            return null;

        // Newest first.
        foreach (string line in log.OutputText.Split('\n'))
        {
            int nul = line.IndexOf('\0', StringComparison.Ordinal);
            if (nul >= 0 && line.AsSpan(nul + 1).StartsWith("clone:", StringComparison.Ordinal))
                return SelectorTime(line[..nul]);
        }

        return null;
    }

    // "origin/main@{1767225600}" with --date=unix.
    private static DateTimeOffset? SelectorTime(string selector)
    {
        int open = selector.LastIndexOf("@{", StringComparison.Ordinal);
        int close = selector.LastIndexOf('}');
        return open >= 0 && close > open + 2
            && long.TryParse(selector.AsSpan(open + 2, close - open - 2), NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
    }

    // The longest configured remote whose name, with a slash, prefixes the part after refs/remotes/.
    private static (string Remote, string Branch)? Mapping(GitRunner git, string repoRoot, string afterRemotes, CancellationToken ct)
    {
        GitResult remotes = git.Run(repoRoot, ["remote"], ct);
        if (!remotes.Succeeded)
            return null;

        string? remote = remotes.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => afterRemotes.StartsWith(name + "/", StringComparison.Ordinal) && afterRemotes.Length > name.Length + 1)
            .OrderByDescending(name => name.Length)
            .FirstOrDefault();
        return remote is null ? null : (remote, afterRemotes[(remote.Length + 1)..]);
    }

    // Only the default mapping says which remote branch the ref copies.
    private static bool DefaultRefspec(GitRunner git, string repoRoot, string remote, CancellationToken ct)
    {
        GitResult specs = git.Run(repoRoot, ["config", "--get-all", $"remote.{remote}.fetch"], ct);
        if (!specs.Succeeded)
            return false;

        string expected = $"refs/heads/*:refs/remotes/{remote}/*";
        return specs.OutputText.Split('\n', StringSplitOptions.TrimEntries)
            .Any(spec => string.Equals(spec.TrimStart('+'), expected, StringComparison.Ordinal));
    }

    // A fetch that found nothing new writes no reflog entry, but rewrites FETCH_HEAD.
    private static DateTimeOffset? FetchHeadTime(GitRunner git, string repoRoot, string remote, string branch, CancellationToken ct)
    {
        GitResult path = git.Run(repoRoot, ["rev-parse", "--git-path", "FETCH_HEAD"], ct);
        GitResult url = git.Run(repoRoot, ["ls-remote", "--get-url", remote], ct);
        if (!path.Succeeded || path.FirstLine.Length == 0 || !url.Succeeded || url.FirstLine.Length == 0)
            return null;

        FileInfo file = new(Path.GetFullPath(path.FirstLine, repoRoot));
        if (!file.Exists)
            return null;

        string expected = NormalizeUrl(url.FirstLine);
        string suffix = $"branch '{branch}' of ";
        bool listed = File.ReadAllLines(file.FullName).Any(line =>
        {
            int at = line.LastIndexOf(suffix, StringComparison.Ordinal);
            return at >= 0 && string.Equals(NormalizeUrl(line[(at + suffix.Length)..]), expected, StringComparison.Ordinal);
        });
        return listed ? new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero) : null;
    }

    /// <summary>
    /// A remote URL as git writes it in <c>FETCH_HEAD</c>: no user part (nor a password with it),
    /// no trailing <c>/</c> or <c>.git</c>.
    /// </summary>
    internal static string NormalizeUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        url = url.Trim();
        int scheme = url.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            int hostStart = scheme + 3;
            int slash = url.IndexOf('/', hostStart);
            int end = slash < 0 ? url.Length : slash;
            int at = end > hostStart ? url.LastIndexOf('@', end - 1, end - hostStart) : -1;
            if (at >= 0)
                url = url[..hostStart] + url[(at + 1)..];
        }
        else
        {
            // scp-like: [user@]host:path, the colon before any slash.
            int colon = url.IndexOf(':', StringComparison.Ordinal);
            int slash = url.IndexOf('/', StringComparison.Ordinal);
            if (colon > 0 && (slash < 0 || colon < slash))
            {
                int at = url.LastIndexOf('@', colon);
                if (at >= 0)
                    url = url[(at + 1)..];
            }
        }

        url = url.TrimEnd('/');
        if (url.EndsWith(".git", StringComparison.Ordinal))
            url = url[..^4];
        return url;
    }

    private static DateTimeOffset? Later(DateTimeOffset? left, DateTimeOffset? right) =>
        left is null ? right : right is null ? left : (left > right ? left : right);
}
