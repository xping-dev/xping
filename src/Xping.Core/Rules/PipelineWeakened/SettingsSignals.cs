// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>A setting's value on one side.</summary>
/// <param name="Text">The value.</param>
/// <param name="Line">The line it is on.</param>
internal sealed record SettingValue(string Text, int Line);

/// <summary>Finds the weakenings of test config and build files (Spec 086 §6–§8).</summary>
internal static class SettingsSignals
{
    /// <summary>The signals of every changed test config and build file.</summary>
    /// <param name="changed">The changed files.</param>
    /// <returns>The signals, in an order that doesn't depend on the files'.</returns>
    public static IReadOnlyList<WeakeningSignal> Find(IReadOnlyList<ChangedFile> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);

        // A pipeline file renamed to a settings path keeps the pipeline role (Spec 011 §6.4).
        SettingsFile[] files =
        [
            .. changed
                .Where(f => f.Role is FileRole.Pipeline or FileRole.TestConfig or FileRole.Build)
                .Select(f => f.File)
                .OrderBy(f => f.Path, StringComparer.Ordinal)
                .ThenBy(f => f.OldPath, StringComparer.Ordinal)
                .SelectMany(SettingsFile.Of),
        ];

        return
        [
            .. files.SelectMany(Of),
            .. SolutionProjects.Removed([.. files.Where(f => f.Kind == SettingsKind.Solution)], changed),
        ];
    }

    /// <summary>The signal of a filter setting that is new or has another value (§5.5).</summary>
    /// <param name="file">The file.</param>
    /// <param name="setting">The setting's name.</param>
    /// <param name="old">Its value on base; null when it has none.</param>
    /// <param name="new">Its value on head; null when it has none.</param>
    public static IEnumerable<WeakeningSignal> Filter(SettingsFile file, string setting, SettingValue? old, SettingValue? @new)
    {
        ArgumentNullException.ThrowIfNull(file);
        string oldFilter = TestCommands.Collapse(old?.Text ?? string.Empty);
        string newFilter = TestCommands.Collapse(@new?.Text ?? string.Empty);
        if (newFilter.Length == 0 || string.Equals(oldFilter, newFilter, StringComparison.Ordinal))
            yield break;

        (string, EvidenceValue)[] data = [("setting", EvidenceValue.Of(setting)), ("newValue", EvidenceValue.Of(newFilter))];
        if (oldFilter.Length == 0)
        {
            yield return file.Signal(
                "testFilterAdded", file.Head!, @new!.Line, PipelineWeakenedText.SettingFilterAdded(setting, newFilter), data);
        }
        else
        {
            yield return file.Signal(
                "testFilterChanged", file.Head!, @new!.Line, PipelineWeakenedText.SettingFilterChanged(setting, oldFilter, newFilter),
                [.. data, ("oldValue", EvidenceValue.Of(oldFilter))]);
        }
    }

    // §4.3: a side whose text was omitted is unreadable.
    private static IEnumerable<WeakeningSignal> Of(SettingsFile file) =>
        file is { Base: { Text: null } } or { Head: { Text: null } } ? [] : file.Kind switch
        {
            SettingsKind.RunSettings => TestConfigPatterns.RunSettings(file),
            SettingsKind.XunitRunner => TestConfigPatterns.XunitRunner(file),
            SettingsKind.TestingPlatform => TestConfigPatterns.TestingPlatform(file),
            SettingsKind.MSBuild => BuildPatterns.MSBuild(file),
            SettingsKind.Xping => PolicyChanges.Find(file),

            // Compared together: a project may move from one to another.
            _ => [],
        };
}
