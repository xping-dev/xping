// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Findings;

/// <summary>
/// The repo-relative path rule of Spec 004 §4.2. Public so a reader of an untrusted file can check
/// a path before it calls a constructor that refuses it (Spec 007 §9).
/// </summary>
public static class RepoPaths
{
    /// <summary>
    /// Whether <paramref name="path"/> is repo-relative with <c>/</c> separators: not empty, no
    /// leading <c>/</c>, no <c>\</c>, no drive letter, no empty, <c>.</c> or <c>..</c> segments.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True when the path is valid.</returns>
    public static bool IsRepoRelative(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\\', StringComparison.Ordinal))
            return false;

        // A Windows path that kept its drive (C:/src/A.cs) isn't relative either.
        if (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
            return false;

        foreach (string segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
                return false;
        }

        return true;
    }

    /// <summary>Throws unless <paramref name="path"/> is repo-relative.</summary>
    /// <param name="path">The path.</param>
    /// <param name="parameterName">The parameter it came from.</param>
    /// <returns>The path.</returns>
    public static string Require(string path, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(path, parameterName);
        if (!IsRepoRelative(path))
            throw new ArgumentException($"'{path}' is not a repo-relative path with '/' separators.", parameterName);
        return path;
    }
}
