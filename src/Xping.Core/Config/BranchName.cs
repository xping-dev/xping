// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Buffers;

namespace Xping.Core.Config;

/// <summary>
/// The history branch check (Spec 005 §6.4): <c>git check-ref-format --branch</c> for a short name,
/// plus no <c>refs/</c> prefix and no pseudo-ref such as <c>HEAD</c>.
/// </summary>
internal static class BranchName
{
    /// <summary>Why <paramref name="name"/> isn't a usable history branch.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The reason, for a message; null when the name is valid.</returns>
    internal static string? Problem(string name)
    {
        if (name.Length == 0)
            return "it is empty";
        if (name.StartsWith("refs/", StringComparison.Ordinal))
            return "write the short branch name, without 'refs/'";
        if (IsPseudoRef(name))
            return "git reads it as a pseudo-ref, not a branch";
        if (string.Equals(name, "@", StringComparison.Ordinal))
            return "'@' alone is not a branch name";
        if (name[0] == '-')
            return "it can't start with '-'";
        foreach (char c in name)
        {
            if (c < ' ' || c == '\u007f')
                return "it can't contain control characters";
            if (" ~^:?*[\\".Contains(c, StringComparison.Ordinal))
                return $"it can't contain '{c}'";
        }

        if (name.Contains("..", StringComparison.Ordinal))
            return "it can't contain '..'";
        if (name.Contains("@{", StringComparison.Ordinal))
            return "it can't contain '@{'";
        if (name[0] == '/' || name[^1] == '/' || name.Contains("//", StringComparison.Ordinal))
            return "it can't start or end with '/' or contain '//'";
        if (name[^1] == '.')
            return "it can't end with '.'";
        foreach (string component in name.Split('/'))
        {
            if (component.StartsWith('.'))
                return "no part of it can start with '.'";
            if (component.EndsWith(".lock", StringComparison.Ordinal))
                return "no part of it can end with '.lock'";
        }

        return null;
    }

    /// <summary>The message for a bad history branch, the same for the file and <c>--history-ref</c>.</summary>
    /// <param name="name">The name.</param>
    /// <param name="problem">What <see cref="Problem"/> returned.</param>
    /// <returns>The message.</returns>
    internal static string Message(string name, string problem) =>
        $"history.ref '{name}' is not a valid branch name: {problem}";

    private static readonly SearchValues<char> PseudoRefChars = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZ_");

    // ^[A-Z_]*HEAD$: HEAD, FETCH_HEAD, ORIG_HEAD and the like.
    private static bool IsPseudoRef(string name) =>
        name.EndsWith("HEAD", StringComparison.Ordinal)
        && name.AsSpan(0, name.Length - 4).IndexOfAnyExcept(PseudoRefChars) < 0;
}
