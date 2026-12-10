// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Changes;

/// <summary>What the classifier reads besides the path (Spec 011 §6).</summary>
/// <param name="Analysis">The base side's <c>analysis</c> section (Spec 005 §10).</param>
/// <param name="AnalyzedLanguages">The union of the registered analyzers' languages (§6.2).</param>
public sealed record ClassificationOptions(AnalysisConfig Analysis, IReadOnlySet<string> AnalyzedLanguages);

/// <summary>A file's language and role, from its path (Spec 011 §6).</summary>
public static class FileClassifier
{
    /// <summary>The language of a file whose extension maps to none.</summary>
    public const string OtherLanguage = "other";

    private static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp",
        [".java"] = "java",
        [".py"] = "python",
        [".js"] = "javascript",
        [".jsx"] = "javascript",
        [".mjs"] = "javascript",
        [".cjs"] = "javascript",
        [".ts"] = "typescript",
        [".tsx"] = "typescript",
        [".mts"] = "typescript",
        [".cts"] = "typescript",
    };

    private static readonly GlobPattern[] PipelineGlobs = Globs(
        ".github/workflows/*.yml", ".github/workflows/*.yaml",
        ".github/actions/**/action.yml", ".github/actions/**/action.yaml",
        ".gitlab-ci.yml", "**/*.gitlab-ci.yml", ".gitlab/**/*.yml", ".gitlab/**/*.yaml",
        "**/azure-pipelines*.yml", "**/azure-pipelines*.yaml",
        ".azure-pipelines/**/*.yml", ".azure-pipelines/**/*.yaml",
        ".azuredevops/**/*.yml", ".azuredevops/**/*.yaml");

    private static readonly GlobPattern[] TestConfigGlobs = Globs(
        "**/*.runsettings", "**/*.testsettings", "**/xunit.runner.json", "**/testconfig.json");

    private static readonly GlobPattern[] BuildGlobs = Globs(
        "**/*.csproj", "**/*.fsproj", "**/*.vbproj", "**/*.props", "**/*.targets",
        "**/*.sln", "**/*.slnx", "**/*.slnf", "**/global.json");

    private static readonly string[] TestFolderNames = ["test", "tests", "__tests__", "spec", "specs"];

    private static readonly string[] TestFolderSuffixes = [".test", ".tests", "-test", "-tests", "_test", "_tests"];

    // Only the root file is read (Spec 005 §3); a nested one is ignored, so it isn't test config.
    private const string RootConfigFile = ".xping.yml";

    // §6.4's ranking, strictest first. Built-in pipeline roles sit above a glob test, and a glob
    // test above a snapshot, unlike §6.3's order for one path.
    private enum Rank
    {
        BuiltInTest,
        Pipeline,
        TestConfig,
        Build,
        GlobTest,
        Snapshot,
        Production,
        Other,
    }

    /// <summary>The language of a path, by extension, case-insensitive (§6.1).</summary>
    /// <param name="path">A repo-relative path.</param>
    /// <returns><c>csharp</c>, <c>java</c>, <c>python</c>, <c>javascript</c>, <c>typescript</c> or <see cref="OtherLanguage"/>.</returns>
    public static string LanguageOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string name = FileName(path);
        int dot = name.LastIndexOf('.');
        return dot >= 0 && Languages.TryGetValue(name[dot..], out string? language) ? language : OtherLanguage;
    }

    /// <summary>The extensions <see cref="LanguageOf"/> maps to a language, with their dot, ordinal.</summary>
    /// <param name="language">A language, as <see cref="LanguageOf"/> returns it.</param>
    /// <returns>The extensions; empty for <see cref="OtherLanguage"/> or an unknown language.</returns>
    public static IReadOnlyList<string> ExtensionsOf(string language)
    {
        ArgumentNullException.ThrowIfNull(language);
        return [.. Languages.Where(l => string.Equals(l.Value, language, StringComparison.Ordinal)).Select(l => l.Key).Order(StringComparer.Ordinal)];
    }

    /// <summary>The role of one path, first match wins (§6.2, §6.3).</summary>
    /// <param name="path">A repo-relative path.</param>
    /// <param name="options">The base side's <c>analysis</c> section and the analyzed languages.</param>
    /// <returns>The role.</returns>
    public static FileRole Classify(string path, ClassificationOptions options) =>
        RoleOf(RankOf(path, options));

    /// <summary>
    /// The role of a file with two paths: each side classified on its own, and the stricter role kept
    /// (§6.4). A test moved to <c>src/</c> stays a test; a workflow moved out of
    /// <c>.github/workflows/</c> stays a pipeline.
    /// </summary>
    /// <param name="path">The head path (the base path of a deleted file).</param>
    /// <param name="oldPath">The base path of a renamed file; null otherwise.</param>
    /// <param name="options">The base side's <c>analysis</c> section and the analyzed languages.</param>
    /// <returns>The role.</returns>
    public static FileRole Classify(string path, string? oldPath, ClassificationOptions options)
    {
        Rank rank = RankOf(path, options);
        if (oldPath is not null)
        {
            Rank old = RankOf(oldPath, options);
            if (old < rank)
                rank = old;
        }

        return RoleOf(rank);
    }

    /// <summary>
    /// §6.2's pipeline, test-config or build lists alone, whatever <c>analysis</c> says. XP010 checks
    /// each side's own path with it (Spec 086 §4.1).
    /// </summary>
    /// <param name="path">A repo-relative path.</param>
    /// <returns><see cref="FileRole.Pipeline"/>, <see cref="FileRole.TestConfig"/>, <see cref="FileRole.Build"/>, or null.</returns>
    public static FileRole? BuiltInRole(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Matches(PipelineGlobs, path))
            return FileRole.Pipeline;
        if (string.Equals(path, RootConfigFile, StringComparison.Ordinal) || Matches(TestConfigGlobs, path))
            return FileRole.TestConfig;
        if (Matches(BuildGlobs, path))
            return FileRole.Build;
        return null;
    }

    private static Rank RankOf(string path, ClassificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);
        AnalysisConfig analysis = options.Analysis;

        bool snapshot = Matches(analysis.Snapshots, path);
        if (!snapshot && IsBuiltInTest(path, options.AnalyzedLanguages))
            return Rank.BuiltInTest;

        switch (BuiltInRole(path))
        {
            case FileRole.Pipeline:
                return Rank.Pipeline;
            case FileRole.TestConfig:
                return Rank.TestConfig;
            case FileRole.Build:
                return Rank.Build;
            default:
                break;
        }

        if (snapshot)
            return Rank.Snapshot;
        if (analysis.Tests is { } tests && Matches(tests, path))
            return Rank.GlobTest;
        if (analysis.Production is not { } production)
            return Rank.Production;
        return Matches(production, path) ? Rank.Production : Rank.Other;
    }

    private static FileRole RoleOf(Rank rank) => rank switch
    {
        Rank.BuiltInTest or Rank.GlobTest => FileRole.Test,
        Rank.Pipeline => FileRole.Pipeline,
        Rank.TestConfig => FileRole.TestConfig,
        Rank.Build => FileRole.Build,
        Rank.Snapshot => FileRole.Snapshot,
        Rank.Production => FileRole.Production,
        _ => FileRole.Other,
    };

    // §6.2: only in a language an analyzer reads, so a Python test file without the Python
    // analyzer is production, not a test that warns XPD008 on every PR.
    private static bool IsBuiltInTest(string path, IReadOnlySet<string> analyzedLanguages)
    {
        string language = LanguageOf(path);
        if (!analyzedLanguages.Contains(language))
            return false;

        string[] segments = path.Split('/');
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (IsTestFolder(segments[i]))
                return true;
        }

        return IsTestFileName(segments[^1], language);
    }

    /// <summary>Whether a folder's name says it holds tests (§6.2).</summary>
    /// <param name="segment">The folder's name.</param>
    internal static bool IsTestFolder(string segment)
    {
        foreach (string name in TestFolderNames)
        {
            if (string.Equals(segment, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (string suffix in TestFolderSuffixes)
        {
            if (segment.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // Case-sensitive, so Acme.UnitTests and IntegrationTests match and Latest doesn't.
        return segment.EndsWith("Test", StringComparison.Ordinal) || segment.EndsWith("Tests", StringComparison.Ordinal);
    }

    private static bool IsTestFileName(string name, string language)
    {
        int dot = name.LastIndexOf('.');
        string stem = dot >= 0 ? name[..dot] : name;

        return language switch
        {
            "csharp" => EndsWithAny(stem, "Test", "Tests"),
            "java" => EndsWithAny(stem, "Test", "Tests", "IT"),
            "python" => stem.StartsWith("test_", StringComparison.Ordinal) || stem.EndsWith("_test", StringComparison.Ordinal),
            "javascript" or "typescript" => EndsWithAny(stem, ".test", ".spec"),
            _ => false,
        };
    }

    private static bool EndsWithAny(string value, params string[] suffixes)
    {
        foreach (string suffix in suffixes)
        {
            if (value.EndsWith(suffix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string FileName(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash >= 0 ? path[(slash + 1)..] : path;
    }

    private static bool Matches(IReadOnlyList<GlobPattern> globs, string path)
    {
        foreach (GlobPattern glob in globs)
        {
            if (glob.IsMatch(path))
                return true;
        }

        return false;
    }

    private static GlobPattern[] Globs(params string[] patterns) =>
        [.. patterns.Select(p => GlobPattern.TryParse(p, out _) ?? throw new InvalidOperationException($"Built-in pattern '{p}' is invalid."))];
}
