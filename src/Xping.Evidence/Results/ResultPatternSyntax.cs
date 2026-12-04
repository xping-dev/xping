// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.Evidence.Results;

/// <summary>
/// The <c>--results</c> pattern syntax (Spec 023 §4.2): a plain path prefix, then Spec 005 §7's glob
/// from the first segment that contains <c>*</c>.
/// </summary>
public static class ResultPatternSyntax
{
    /// <summary>Checks a command-line pattern before anything runs.</summary>
    /// <param name="commandLinePattern">One <c>--results</c> value.</param>
    /// <returns>Null when valid; else an XPD009 with no file, which the CLI turns into exit 64.</returns>
    public static Diagnostic? Validate(string commandLinePattern)
    {
        ArgumentNullException.ThrowIfNull(commandLinePattern);
        return Problem(commandLinePattern) is { } problem
            ? DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, $"--results '{commandLinePattern}': {problem}")
            : null;
    }

    /// <summary>The pattern with <c>/</c> separators: <c>\</c> becomes <c>/</c> on Windows only.</summary>
    internal static string Normalize(string pattern) =>
        OperatingSystem.IsWindows() ? pattern.Replace('\\', '/') : pattern;

    /// <summary>
    /// Splits a normalized pattern at its first segment that contains <c>*</c>. Null glob for a
    /// literal path.
    /// </summary>
    internal static (string Prefix, string? Glob) Split(string pattern)
    {
        int star = pattern.IndexOf('*', StringComparison.Ordinal);
        if (star < 0)
            return (pattern, null);

        int slash = pattern.LastIndexOf('/', star);
        if (slash < 0)
            return (string.Empty, pattern);

        // A root ("/", "C:/") stays a root, not an empty or drive-relative prefix.
        string prefix = pattern[..slash];
        if (prefix.Length == 0 || (prefix.Length == 2 && prefix[1] == ':'))
            prefix += "/";

        return (prefix, pattern[(slash + 1)..]);
    }

    private static string? Problem(string pattern)
    {
        if (pattern.Length == 0)
            return "a results path can't be empty.";

        if (!OperatingSystem.IsWindows() && pattern.Contains('\\', StringComparison.Ordinal))
            return "'\\' is not a separator here; separate folders with '/'.";

        (_, string? glob) = Split(Normalize(pattern));
        if (glob is null)
            return null;

        // They look like glob syntax but the matcher reads them literally, so a pattern using them
        // would mean something other than it looks like (Spec 005 §7).
        foreach (char c in "?{}!")
        {
            if (glob.Contains(c, StringComparison.Ordinal))
                return $"'{c}' isn't supported after the first '*'; use only '*' and '**'.";
        }

        if (glob[^1] == '/')
            return $"a pattern can't end with '/'; write '{pattern}**'.";

        foreach (string segment in glob.Split('/'))
        {
            if (segment is "." or "..")
                return $"a '{segment}' segment can't follow the first '*'; put it in the folder before the pattern.";
            if (segment.Length == 0)
                return "a pattern can't hold an empty folder name ('//') after the first '*'.";
        }

        return null;
    }
}
