// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Findings;

namespace Xping.Core.Results;

/// <summary>
/// Keeps secrets and runner paths out of a check result (Spec 007 §2, §12). Pure: the caller
/// passes the two directories and a snapshot of the known secrets, so the same inputs give the
/// same text whatever else the process registered.
/// </summary>
public sealed class MessageScrubber
{
    private readonly string? _repoRoot;
    private readonly string? _homeDirectory;
    private readonly SecretScrubber _secrets;

    /// <summary>Creates a scrubber.</summary>
    /// <param name="repoRoot">The repository root, absolute; null when unknown.</param>
    /// <param name="homeDirectory">The user's home directory, absolute; null when unknown.</param>
    /// <param name="secrets">The known secrets and the built-in patterns.</param>
    public MessageScrubber(string? repoRoot, string? homeDirectory, SecretScrubber secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        _repoRoot = Directory(repoRoot);
        _homeDirectory = Directory(homeDirectory);
        _secrets = secrets;
    }

    /// <summary>A scrubber with no directories and no known secrets: the secret patterns only.</summary>
    public static MessageScrubber PatternsOnly { get; } = new(null, null, SecretScrubber.PatternsOnly);

    /// <summary>
    /// Scrubs secrets from <paramref name="message"/>, then removes the repository root (and the
    /// separator after it) and replaces the home directory with <c>~</c>, with either separator.
    /// </summary>
    /// <param name="message">A diagnostic message.</param>
    /// <returns>The scrubbed message.</returns>
    public string ScrubMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string text = _secrets.Scrub(message);

        // The root first: it is usually under the home directory.
        if (_repoRoot is not null)
        {
            foreach (string root in Forms(_repoRoot))
                text = ReplaceDirectory(text, root, keepSeparator: false, ".");
        }

        if (_homeDirectory is not null)
        {
            foreach (string home in Forms(_homeDirectory))
                text = ReplaceDirectory(text, home, keepSeparator: true, "~");
        }

        return text;
    }

    /// <summary>
    /// A path as the result writes it: repo-relative with <c>/</c>. A path under the repository
    /// root loses the root; any other path that isn't repo-relative keeps only its file name. A
    /// repo-relative path, including XPD012's <c>&lt;base-sha&gt;:.xping.yml</c>, is kept.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The path to write; null when nothing of it is a file name.</returns>
    public string? ScrubPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (RepoPaths.IsRepoRelative(path))
            return path;

        string normalized = path.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized[2..];
        if (RepoPaths.IsRepoRelative(normalized))
            return normalized;

        if (_repoRoot is not null)
        {
            string root = _repoRoot.Replace('\\', '/') + "/";
            if (normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && RepoPaths.IsRepoRelative(normalized[root.Length..]))
            {
                return normalized[root.Length..];
            }
        }

        string name = normalized[(normalized.LastIndexOf('/') + 1)..];
        return RepoPaths.IsRepoRelative(name) ? name : null;
    }

    /// <summary>A diagnostic with its message and file scrubbed.</summary>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <returns>The scrubbed diagnostic.</returns>
    public Diagnostic Scrub(Diagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        return diagnostic with
        {
            Message = ScrubMessage(diagnostic.Message),
            File = diagnostic.File is null ? null : ScrubPath(diagnostic.File),
        };
    }

    /// <summary>Inputs with every result file's path scrubbed.</summary>
    /// <param name="inputs">The inputs.</param>
    /// <returns>The scrubbed inputs, results ordered by path.</returns>
    public CheckInputs Scrub(CheckInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return inputs with
        {
            Results =
            [
                .. inputs.Results
                    .Select(result => result with { Path = ScrubPath(result.Path) ?? UnnamedFile })
                    .OrderBy(result => result.Path, StringComparer.Ordinal),
            ],
        };
    }

    // A result path is required; this stands in for one with no file name left ("/", "C:").
    private const string UnnamedFile = "unnamed";

    // Trailing separators trimmed. A root of "/" or "C:\" would scrub every separator, so it is
    // ignored: no real repository or home directory is the file system root.
    private static string? Directory(string? path)
    {
        string? trimmed = path?.TrimEnd('/', '\\');
        return string.IsNullOrEmpty(trimmed) || (trimmed.Length == 2 && trimmed[1] == ':') ? null : trimmed;
    }

    // Replaces each whole-directory occurrence of `directory`: followed by a separator, it becomes
    // `replacement` and the separator (or nothing at all, without keepSeparator); at the end of a
    // path, `replacement`. "/work/r" in "/work/r2" is another directory and is left alone. Case is
    // ignored: Windows and macOS paths are case-insensitive, and scrubbing too much is harmless.
    private static string ReplaceDirectory(string text, string directory, bool keepSeparator, string replacement)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        int start = 0;
        while (start < text.Length)
        {
            int found = text.IndexOf(directory, start, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
                break;

            // "/home/u" in "/backup/home/u" is inside another path: not a whole directory.
            if (InsidePath(text, found))
            {
                builder.Append(text, start, found + 1 - start);
                start = found + 1;
                continue;
            }

            int end = found + directory.Length;
            char? next = end < text.Length ? text[end] : null;
            builder.Append(text, start, found - start);
            if (next is '/' or '\\')
            {
                if (keepSeparator)
                    builder.Append(replacement).Append(next.Value);
                end++;
            }
            else if (next is null || !ContinuesName(text, end))
            {
                builder.Append(replacement);
            }
            else
            {
                builder.Append(text, found, directory.Length);
            }

            start = end;
        }

        return builder.Append(text, start, text.Length - start).ToString();
    }

    // Whether the character at `index` carries on the directory's last name ("/work/r2",
    // "/work/r.git"), rather than ending it ("/work/r.", "/work/r'").
    private static bool ContinuesName(string text, int index)
    {
        char c = text[index];
        if (c == '.')
            return index + 1 < text.Length && char.IsLetterOrDigit(text[index + 1]);
        return char.IsLetterOrDigit(c) || c is '-' or '_' or '~';
    }

    // Whether the match at `index` is part of a longer path or name. A separator before it counts
    // only after a name ("/backup" + "/C:/a"), so "file:///home/u", "//home/u" and "\\?\C:\a" still
    // start a whole directory.
    private static bool InsidePath(string text, int index)
    {
        if (index == 0)
            return false;
        char before = text[index - 1];
        if (before is '/' or '\\')
            return index >= 2 && IsNameChar(text[index - 2]);
        return IsNameChar(before);
    }

    private static bool IsNameChar(char c) =>
        char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or '~';

    private static IEnumerable<string> Forms(string path)
    {
        string forward = path.Replace('\\', '/');
        string backward = path.Replace('/', '\\');
        yield return forward;
        if (!string.Equals(forward, backward, StringComparison.Ordinal))
            yield return backward;
    }
}
