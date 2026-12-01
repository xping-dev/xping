// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.FileSystemGlobbing;

namespace Xping.Core.Config;

/// <summary>
/// A path pattern from <c>.xping.yml</c> (Spec 005 §7): repo-relative, <c>/</c> separators,
/// anchored at the repo root, case-sensitive on every OS. <c>*</c> matches within one segment,
/// <c>**</c> any number of segments; dot names aren't special and <c>[</c> <c>]</c> are literal.
/// </summary>
public sealed class GlobPattern
{
    // Any absolute root works: the matcher only needs one to anchor relative paths. A fixed one keeps
    // matching independent of the current directory.
    private static readonly string Root = Path.GetFullPath(Path.DirectorySeparatorChar + "xping-glob-root");

    private readonly Matcher _matcher;

    private GlobPattern(string pattern)
    {
        Pattern = pattern;
        _matcher = new Matcher(StringComparison.Ordinal);
        _matcher.AddInclude(pattern);
    }

    /// <summary>The pattern as written.</summary>
    public string Pattern { get; }

    /// <summary>Whether a file matches, in memory.</summary>
    /// <param name="repoRelativePath">The file's path from the repo root, <c>/</c> separators.</param>
    /// <returns>True when it matches.</returns>
    public bool IsMatch(string repoRelativePath)
    {
        ArgumentNullException.ThrowIfNull(repoRelativePath);
        if (repoRelativePath.Length == 0)
            return false;
        return _matcher.Match(Root, [repoRelativePath]).HasMatches;
    }

    /// <summary>Checks a pattern against the dialect and builds it.</summary>
    /// <param name="pattern">The pattern as written.</param>
    /// <param name="error">Why it was refused, as message text; null when accepted.</param>
    /// <returns>The pattern, or null when refused.</returns>
    public static GlobPattern? TryParse(string pattern, out string? error)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        error = Check(pattern);
        return error is null ? new GlobPattern(pattern) : null;
    }

    /// <inheritdoc/>
    public override string ToString() => Pattern;

    private static string? Check(string pattern)
    {
        if (pattern.Length == 0)
            return "a path pattern can't be empty";
        if (pattern.Contains('\\', StringComparison.Ordinal))
            return $"path pattern '{pattern}' contains '\\'; separate folders with '/'";
        if (pattern[0] == '/')
            return $"path pattern '{pattern}' starts with '/'; patterns are relative to the repo root";
        if (pattern.Length >= 2 && char.IsAsciiLetter(pattern[0]) && pattern[1] == ':')
            return $"path pattern '{pattern}' names a drive; patterns are relative to the repo root";
        if (pattern[^1] == '/')
            return $"path pattern '{pattern}' ends with '/'; write '{pattern}**'";

        // They look like glob syntax but the matcher reads them literally, so a pattern using them
        // would mean something other than it looks like.
        foreach (char c in "?{}!")
        {
            if (pattern.Contains(c, StringComparison.Ordinal))
                return $"path pattern '{pattern}' contains '{c}', which isn't supported; use only '*' and '**'";
        }

        foreach (string segment in pattern.Split('/'))
        {
            if (segment is "." or "..")
                return $"path pattern '{pattern}' contains a '{segment}' segment; patterns are relative to the repo root";
        }

        return null;
    }
}
