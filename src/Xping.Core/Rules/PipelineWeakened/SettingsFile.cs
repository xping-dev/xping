// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>What reads a test config or build file (Spec 086 §4.1).</summary>
internal enum SettingsKind
{
    /// <summary>A <c>*.runsettings</c> file.</summary>
    RunSettings,

    /// <summary><c>xunit.runner.json</c>.</summary>
    XunitRunner,

    /// <summary><c>testconfig.json</c>.</summary>
    TestingPlatform,

    /// <summary>The root <c>.xping.yml</c>.</summary>
    Xping,

    /// <summary>An MSBuild project, props or targets file.</summary>
    MSBuild,

    /// <summary>A solution.</summary>
    Solution,
}

/// <summary>One side of a test config or build file that is there.</summary>
/// <param name="Path">The path on this side.</param>
/// <param name="Side">Which side.</param>
/// <param name="Text">The text; null when it was omitted.</param>
internal sealed record SettingsSide(string Path, LocationSide Side, string? Text)
{
    // What XmlReader counts as the end of a line, so its line numbers index Lines.
    private static readonly string[] LineBreaks = ["\r\n", "\n", "\r"];

    /// <summary>The text's lines as written.</summary>
    public IReadOnlyList<string> Lines { get; } = Text?.Split(LineBreaks, StringSplitOptions.None) ?? [];
}

/// <summary>A changed test config or build file, or one half of one whose kind changed (Spec 086 §4.1).</summary>
/// <param name="Path">The path findings are on: the head path, or the base path of a deleted file.</param>
/// <param name="RenamedTo">The head path when the file was renamed; null otherwise.</param>
/// <param name="Kind">What reads it.</param>
/// <param name="Base">The base side; null when absent.</param>
/// <param name="Head">The head side; null when absent.</param>
internal sealed record SettingsFile(string Path, string? RenamedTo, SettingsKind Kind, SettingsSide? Base, SettingsSide? Head)
{
    /// <summary>The kind of file a path is, from that path alone.</summary>
    /// <param name="path">A repo-relative path.</param>
    /// <returns>The kind; null when XP010 has no pattern for it.</returns>
    public static SettingsKind? KindOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return (FileClassifier.BuiltInRole(path), Extension(path)) switch
        {
            (FileRole.TestConfig, ".runsettings") => SettingsKind.RunSettings,
            (FileRole.TestConfig, ".yml") => SettingsKind.Xping,
            (FileRole.TestConfig, ".json") => path.EndsWith("xunit.runner.json", StringComparison.Ordinal)
                ? SettingsKind.XunitRunner
                : SettingsKind.TestingPlatform,
            (FileRole.Build, ".sln" or ".slnx" or ".slnf") => SettingsKind.Solution,
            (FileRole.Build, not ".json") => SettingsKind.MSBuild,
            _ => null,
        };
    }

    /// <summary>The files of one changed file: none, one, or two when its kind changed.</summary>
    /// <param name="file">The changed file.</param>
    public static IEnumerable<SettingsFile> Of(SourceFilePair file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string oldPath = file.OldPath ?? file.Path;
        SettingsKind? oldKind = file.Status == FileChangeStatus.Added ? null : KindOf(oldPath);
        SettingsKind? newKind = file.Status == FileChangeStatus.Deleted ? null : KindOf(file.Path);
        SettingsSide old = new(oldPath, LocationSide.Base, file.OldText);
        SettingsSide @new = new(file.Path, LocationSide.Head, file.NewText);
        string? renamedTo = file.Status != FileChangeStatus.Deleted && !string.Equals(oldPath, file.Path, StringComparison.Ordinal) ? file.Path : null;

        if (oldKind is { } kind && oldKind == newKind)
        {
            yield return new SettingsFile(file.Path, renamedTo, kind, old, @new);
            yield break;
        }

        if (oldKind is { } removed)
            yield return new SettingsFile(file.Path, renamedTo, removed, old, null);
        if (newKind is { } added)
            yield return new SettingsFile(file.Path, renamedTo, added, null, @new);
    }

    /// <summary>Whether a path is an MSBuild project, not a props or targets file.</summary>
    /// <param name="path">The path.</param>
    public static bool IsProject(string path) => Extension(path) is ".csproj" or ".fsproj" or ".vbproj";

    /// <summary>A path's extension with its dot; empty without one.</summary>
    /// <param name="path">The path.</param>
    public static string Extension(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return dot < 0 ? string.Empty : name[dot..];
    }

    /// <summary>A signal at a line of one of the sides.</summary>
    /// <param name="kind">The evidence kind.</param>
    /// <param name="side">The anchor's side.</param>
    /// <param name="line">The anchor's line; null when unknown.</param>
    /// <param name="message">What happened, without the full stop.</param>
    /// <param name="data">The kind's own evidence data.</param>
    public WeakeningSignal Signal(
        string kind, SettingsSide side, int? line, string message, params IEnumerable<(string Key, EvidenceValue Value)> data) =>
        WeakeningSignal.At(kind, Path, RenamedTo, side.Path, side.Side, side.Lines, line, message, data);
}
