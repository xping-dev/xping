// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.RegularExpressions;
using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>The test projects of solutions (Spec 086 §7.2).</summary>
internal static partial class SolutionProjects
{
    /// <summary>The signals of test projects the changed solutions no longer build.</summary>
    /// <param name="solutions">The changed solutions.</param>
    /// <param name="changed">Every changed file.</param>
    public static IEnumerable<WeakeningSignal> Removed(IReadOnlyList<SettingsFile> solutions, IReadOnlyList<ChangedFile> changed)
    {
        ArgumentNullException.ThrowIfNull(solutions);
        ArgumentNullException.ThrowIfNull(changed);

        // Null for a head that can't be read: it is silent (§4.3).
        (SettingsFile File, IReadOnlyList<SettingValue>? Head)[] files =
            [.. solutions.Select(f => (f, f.Head is null ? [] : Of(f.Head)))];
        HashSet<string> built = new(files.SelectMany(f => f.Head ?? []).Select(p => p.Text), StringComparer.Ordinal);
        HashSet<string> deleted = new(
            changed.Where(f => f.File.Status == FileChangeStatus.Deleted).Select(f => f.File.Path), StringComparer.Ordinal);
        Dictionary<string, string> renamed = changed
            .Where(f => f.File is { Status: FileChangeStatus.Renamed, OldPath: not null })
            .DistinctBy(f => f.File.OldPath, StringComparer.Ordinal)
            .ToDictionary(f => f.File.OldPath!, f => f.File.Path, StringComparer.Ordinal);

        foreach ((SettingsFile file, IReadOnlyList<SettingValue>? head) in files)
        {
            if (head is null || file.Base is null || Of(file.Base) is not { } projects)
                continue;

            foreach (SettingValue project in projects.DistinctBy(p => p.Text, StringComparer.Ordinal))
            {
                string path = project.Text;
                if (IsTest(path) && !deleted.Contains(path) && !built.Contains(renamed.GetValueOrDefault(path, path)))
                {
                    yield return file.Signal(
                        "testProjectRemoved", file.Base, project.Line, PipelineWeakenedText.ProjectRemoved(path), ("project", EvidenceValue.Of(path)));
                }
            }
        }
    }

    // A solution's projects, as paths from the repo root; null for one that can't be read.
    private static List<SettingValue>? Of(SettingsSide side)
    {
        if (side.Text is null)
            return null;

        string folder = Folder(side.Path);
        switch (SettingsFile.Extension(side.Path))
        {
            case ".slnx":
                return XmlTree.Read(side.Text) is { } root
                    ? Resolved(folder, root.Descendants().Named("Project")
                        .Select(e => new SettingValue(e.Attribute("Path")?.Value ?? string.Empty, XmlTree.LineOf(e))))
                    : null;
            case ".slnf":
                return JsonTree.Read(side.Text) is { } filter ? OfFilter(folder, filter) : null;
            default:
                return Resolved(folder, side.Lines
                    .Select((line, i) => (Match: SolutionEntry().Match(line), Line: i + 1))
                    .Where(e => e.Match.Success)
                    .Select(e => new SettingValue(e.Match.Groups["path"].Value, e.Line)));
        }
    }

    // Its paths are relative to the folder of the solution it filters.
    private static List<SettingValue> OfFilter(string folder, JsonItem filter)
    {
        if (filter.Properties.GetValueOrDefault("solution") is not { } solution
            || solution.Properties.GetValueOrDefault("path")?.Text is not { } target
            || Resolve(folder, target) is not { } path
            || solution.Properties.GetValueOrDefault("projects") is not { } projects)
        {
            return [];
        }

        return Resolved(Folder(path), projects.Items
            .Where(i => i.Kind == JsonTokenType.String)
            .Select(i => new SettingValue(i.Text!, i.Line)));
    }

    // Entries that aren't project files are solution folders.
    private static List<SettingValue> Resolved(string folder, IEnumerable<SettingValue> projects) =>
    [
        .. projects
            .Select(p => (Path: Resolve(folder, p.Text), p.Line))
            .Where(p => p.Path is not null && SettingsFile.Extension(p.Path).EndsWith("proj", StringComparison.Ordinal))
            .Select(p => new SettingValue(p.Path!, p.Line)),
    ];

    // Null for a path out of the repository.
    private static string? Resolve(string folder, string path)
    {
        List<string> segments = [.. folder.Split('/', StringSplitOptions.RemoveEmptyEntries)];
        foreach (string segment in path.Trim().Replace('\\', '/').Split('/'))
        {
            if (segment is "" or ".")
                continue;
            if (segment is not "..")
                segments.Add(segment);
            else if (segments.Count > 0)
                segments.RemoveAt(segments.Count - 1);
            else
                return null;
        }

        return string.Join('/', segments);
    }

    private static string Folder(string path) => path[..Math.Max(0, path.LastIndexOf('/'))];

    private static bool IsTest(string project)
    {
        string[] segments = project.Split('/');
        string stem = segments[^1][..^SettingsFile.Extension(project).Length];
        return segments.SkipLast(1).Any(FileClassifier.IsTestFolder)
            || stem.EndsWith("Test", StringComparison.Ordinal)
            || stem.EndsWith("Tests", StringComparison.Ordinal);
    }

    [GeneratedRegex(
        """^\s*Project\("[^"]*"\)\s*=\s*"[^"]*"\s*,\s*"(?<path>[^"]*)",""",
        RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant)]
    private static partial Regex SolutionEntry();
}
