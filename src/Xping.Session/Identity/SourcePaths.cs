// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Identity;

/// <summary>
/// Makes a test's source path repository-relative (Spec 020 §5.4, Spec 061 §3), one rule for every
/// producer of <c>identity.source.file</c>.
/// </summary>
public static class SourcePaths
{
    /// <summary>Makes a path relative to the repository root.</summary>
    /// <param name="file">The path a report or a PDB gives.</param>
    /// <param name="repositoryRoot">The checkout root.</param>
    /// <returns>
    /// The path relative to the root with <c>/</c> separators, or <see langword="null"/> when it is
    /// not under the root, has a <c>..</c> segment, is relative, or there is no root.
    /// </returns>
    /// <remarks>
    /// A relative path is relative to the writer's working directory, which a report doesn't name;
    /// read against the root it could point at the wrong file. "Under" means the root followed by
    /// <c>/</c>, so <c>/r/acme</c> never claims <c>/r/acme-other/x</c>. Case is ignored only when
    /// the root has a drive letter.
    /// </remarks>
    public static string? RepoRelative(string? file, string? repositoryRoot)
    {
        if (string.IsNullOrWhiteSpace(file) || string.IsNullOrWhiteSpace(repositoryRoot))
            return null;

        string path = Normalize(file!);
        string normalizedRoot = Normalize(repositoryRoot!);
        string root = normalizedRoot.TrimEnd('/');

        if (!IsRooted(path) || !IsRooted(repositoryRoot!) || root.Length == 0)
            return null;

        StringComparison comparison = HasDriveLetter(normalizedRoot) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(root + "/", comparison))
            return null;

        string relative = path.Substring(root.Length + 1);
        if (relative.Length == 0 || relative.Split('/').Contains(".."))
            return null;

        return relative;
    }

    /// <summary>
    /// Returns whether a path is rooted: it starts with <c>/</c>, <c>\</c>, or a drive letter
    /// followed by <c>:\</c> or <c>:/</c>.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns><see langword="true"/> when it is rooted.</returns>
    /// <remarks>
    /// The same on every host, unlike <c>Path.IsPathRooted</c>, so a Windows report reads alike on a
    /// Linux runner.
    /// </remarks>
    public static bool IsRooted(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        string text = path!.TrimStart();
        return text.Length > 0 && (text[0] == '/' || text[0] == '\\' || HasDriveLetter(text));
    }

    private static bool HasDriveLetter(string path) =>
        path.Length >= 3 && IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '/' || path[2] == '\\');

    private static bool IsAsciiLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static string Normalize(string path)
    {
        string text = path.Trim().Replace('\\', '/');
        while (text.StartsWith("./", StringComparison.Ordinal))
            text = text.Substring(2);

        return text;
    }
}
