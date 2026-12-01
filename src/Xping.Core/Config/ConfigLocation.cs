// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.Core.Config;

/// <summary>
/// Where <c>.xping.yml</c> is and which files are ignored (Spec 005 §3). Pure: the caller runs git.
/// </summary>
public static class ConfigLocation
{
    /// <summary>The config file's name. The path can't be changed.</summary>
    public const string FileName = ".xping.yml";

    private const string MisnamedFileName = ".xping.yaml";

    /// <summary>The path of the one config file Xping reads.</summary>
    /// <param name="repoRoot">
    /// <c>git rev-parse --show-toplevel</c>; null outside a git repo.
    /// </param>
    /// <param name="currentDirectory">The current directory, used outside a git repo.</param>
    /// <returns><c>&lt;repo root&gt;/.xping.yml</c>.</returns>
    public static string Resolve(string? repoRoot, string currentDirectory)
    {
        ArgumentNullException.ThrowIfNull(currentDirectory);
        return Path.Combine(string.IsNullOrEmpty(repoRoot) ? currentDirectory : repoRoot, FileName);
    }

    /// <summary>
    /// An <see cref="DiagnosticCodes.ConfigFileIgnored"/> warning for every tracked config file other
    /// than the root <c>.xping.yml</c>: nested ones, and <c>.xping.yaml</c> anywhere.
    /// </summary>
    /// <param name="trackedPaths">Repo-relative paths from <c>git ls-files</c>, <c>/</c> separators.</param>
    /// <returns>The warnings, in ordinal path order.</returns>
    public static IReadOnlyList<Diagnostic> IgnoredFiles(IEnumerable<string> trackedPaths)
    {
        ArgumentNullException.ThrowIfNull(trackedPaths);
        return
        [
            .. trackedPaths
                .Where(IsIgnoredConfig)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(path => DiagnosticCodes.Create(
                    DiagnosticCodes.ConfigFileIgnored,
                    $"ignored: Xping reads only the root `{FileName}`; move per-folder policy into `overrides`",
                    path)),
        ];
    }

    private static bool IsIgnoredConfig(string path)
    {
        if (string.Equals(path, FileName, StringComparison.Ordinal))
            return false;
        int slash = path.LastIndexOf('/');
        string name = slash < 0 ? path : path[(slash + 1)..];
        return string.Equals(name, FileName, StringComparison.Ordinal)
            || string.Equals(name, MisnamedFileName, StringComparison.Ordinal);
    }
}
