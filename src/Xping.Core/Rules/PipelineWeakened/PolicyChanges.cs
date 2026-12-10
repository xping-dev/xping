// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Findings;
using Xping.Core.Policy;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>What a change to <c>.xping.yml</c> weakens once merged (Spec 086 §8).</summary>
internal static class PolicyChanges
{
    private const string TestsKey = "analysis.tests";
    private const string SnapshotsKey = "analysis.snapshots";

    /// <summary>The signals of a changed <c>.xping.yml</c>.</summary>
    /// <param name="file">The file.</param>
    public static IEnumerable<WeakeningSignal> Find(SettingsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (ConfigSide.Load(file.Base) is not { } old || ConfigSide.Load(file.Head) is not { } @new)
            return [];

        return [.. Policy(file, old, @new), .. Suppressions(file, old, @new), .. Analysis(file, old, @new)];
    }

    /// <summary>A path that stands for the ones a glob matches.</summary>
    /// <param name="glob">The glob.</param>
    /// <returns>The path; null when the glob doesn't match it.</returns>
    internal static string? Witness(GlobPattern glob)
    {
        ArgumentNullException.ThrowIfNull(glob);
        string path = string.Join('/', glob.Pattern.Split('/').Select(s => s is "**" ? "x" : s.Replace('*', 'x')));
        return glob.IsMatch(path) ? path : null;
    }

    private static IEnumerable<WeakeningSignal> Policy(SettingsFile file, ConfigSide old, ConfigSide @new)
    {
        (string? Path, string? Glob)[] probes =
        [
            (null, null),
            .. old.Config.Overrides.Concat(@new.Config.Overrides)
                .SelectMany(o => o.Paths)
                .DistinctBy(g => g.Pattern, StringComparer.Ordinal)
                .OrderBy(g => g.Pattern, StringComparer.Ordinal)
                .Select(g => (Witness(g), g.Pattern))
                .Where(p => p.Item1 is not null),
        ];

        foreach (RuleDescriptor rule in RuleCatalog.All.Where(r => !r.LevelLocked).OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            // One signal per pair of deciding entries. An agent run decided by the same entries as
            // any other run is the same lowering, so the agent probes add only the overlay's own.
            HashSet<(string?, string?)> seen = [];
            foreach (bool agents in (bool[])[false, true])
            {
                foreach ((string? path, string? glob) in probes)
                {
                    PolicyDecision before = PolicyEngine.Decide(old.Config, rule, path, agents);
                    PolicyDecision after = PolicyEngine.Decide(@new.Config, rule, path, agents);
                    if (after.Level < before.Level && seen.Add((before.EntryPath, after.EntryPath)))
                        yield return Lowered(file, old, @new, rule.Id, before, after, glob, agents);
                }
            }
        }
    }

    private static WeakeningSignal Lowered(
        SettingsFile file, ConfigSide old, ConfigSide @new, string rule, PolicyDecision before, PolicyDecision after, string? scope, bool agents)
    {
        string oldLevel = ConfigValues.Name(before.Level);
        string newLevel = ConfigValues.Name(after.Level);
        List<(string, EvidenceValue)> data =
        [
            ("rule", EvidenceValue.Of(rule)),
            ("oldLevel", EvidenceValue.Of(oldLevel)),
            ("newLevel", EvidenceValue.Of(newLevel)),
            ("agents", EvidenceValue.Of(agents)),
        ];
        if (scope is not null)
            data.Add(("scope", EvidenceValue.Of(scope)));
        if (before.EntryPath is { } oldEntry)
            data.Add(("oldEntry", EvidenceValue.Of(oldEntry)));
        if (after.EntryPath is { } newEntry)
            data.Add(("newEntry", EvidenceValue.Of(newEntry)));

        // Without an entry head is at the catalog default, so one on base had raised it.
        ConfigSide side = after.EntryPath is null ? old : @new;
        return side.Signal(
            file, "policyLowered", side.LineOf((after.EntryPath ?? before.EntryPath)!),
            PipelineWeakenedText.PolicyLowered(rule, oldLevel, newLevel, scope, agents), data);
    }

    // `test` suppressions apply at once and are Spec 019's to show.
    private static IEnumerable<WeakeningSignal> Suppressions(SettingsFile file, ConfigSide old, ConfigSide @new)
    {
        HashSet<string> known = new(old.Config.Suppressions.Select(s => s.Key), StringComparer.Ordinal);
        foreach (Suppression suppression in @new.Config.Suppressions)
        {
            if (suppression.Target is not PathTarget target || !known.Add(suppression.Key))
                continue;

            string[] rules = [.. suppression.Rules.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            string pattern = target.Pattern.Pattern;
            yield return @new.Signal(
                file, "suppressionAdded", suppression.Line, PipelineWeakenedText.SuppressionAdded(rules, pattern),
                [
                    ("rules", EvidenceValue.List(rules.Select(EvidenceValue.Of))),
                    ("pattern", EvidenceValue.Of(pattern)),
                    ("reason", EvidenceValue.Of(suppression.Reason)),
                ]);
        }
    }

    private static IEnumerable<WeakeningSignal> Analysis(SettingsFile file, ConfigSide old, ConfigSide @new)
    {
        string[] oldTests = Patterns(old.Config.Analysis.Tests);
        string[] newTests = Patterns(@new.Config.Analysis.Tests);
        string[] oldSnapshots = Patterns(old.Config.Analysis.Snapshots);
        string[] newSnapshots = Patterns(@new.Config.Analysis.Snapshots);
        return
        [
            .. oldTests.Except(newTests, StringComparer.Ordinal).Select(p => Removed(TestsKey, p)),
            .. oldSnapshots.Except(newSnapshots, StringComparer.Ordinal).Select(p => Removed(SnapshotsKey, p)),
            .. newSnapshots.Except(oldSnapshots, StringComparer.Ordinal).Where(CouldNameSource).Select(Added),
        ];

        WeakeningSignal Removed(string key, string pattern)
        {
            int? headKey = @new.LineOf(key);
            return (headKey is null ? old : @new).Signal(
                file, "analysisNarrowed", headKey ?? old.LineOfItem(key, pattern),
                PipelineWeakenedText.GlobRemoved(key, pattern), Data(key, "removed", pattern));
        }

        // A default pattern that is back is on no line of head: base's key, now gone, replaced it.
        WeakeningSignal Added(string pattern)
        {
            int? headItem = @new.LineOfItem(SnapshotsKey, pattern);
            return (headItem is null ? old : @new).Signal(
                file, "analysisNarrowed", headItem ?? old.LineOf(SnapshotsKey),
                PipelineWeakenedText.GlobAdded(SnapshotsKey, pattern), Data(SnapshotsKey, "added", pattern));
        }

        static (string, EvidenceValue)[] Data(string key, string change, string pattern) =>
            [("key", EvidenceValue.Of(key)), ("change", EvidenceValue.Of(change)), ("pattern", EvidenceValue.Of(pattern))];
    }

    private static string[] Patterns(IReadOnlyList<GlobPattern>? globs) => [.. (globs ?? []).Select(g => g.Pattern)];

    // A file it matches is never a test (Spec 005 §6.5).
    private static bool CouldNameSource(string pattern) =>
        pattern.EndsWith('*') || !string.Equals(FileClassifier.LanguageOf(pattern), FileClassifier.OtherLanguage, StringComparison.Ordinal);

    // One side; an absent one is the defaults, with no line to point at.
    private sealed class ConfigSide(SettingsSide? side, XpingConfig config)
    {
        private readonly PipelineYaml _yaml = PipelineYaml.Read(side?.Text ?? string.Empty);

        public XpingConfig Config { get; } = config;

        /// <summary>Loads a side; null when it is invalid.</summary>
        public static ConfigSide? Load(SettingsSide? side)
        {
            XpingConfig? config = side is null ? XpingConfig.Default : ConfigLoader.Parse(side.Text!, side.Path).Config;
            return config is null ? null : new ConfigSide(side, config);
        }

        /// <summary>The line of a key, such as <c>overrides[0].policy.default</c>; null when the file lacks it.</summary>
        public int? LineOf(string keyPath) => Find(keyPath)?.Line;

        /// <summary>The line of a pattern in a list; null when the file lacks it.</summary>
        public int? LineOfItem(string keyPath, string pattern) =>
            (Find(keyPath)?.Value as YamlSequence)?.Items.FirstOrDefault(i => string.Equals(i.Scalar, pattern, StringComparison.Ordinal))?.Line;

        public WeakeningSignal Signal(
            SettingsFile file, string kind, int? line, string message, IEnumerable<(string, EvidenceValue)> data)
        {
            SettingsSide anchor = (side ?? file.Head ?? file.Base)!;
            return WeakeningSignal.At(kind, file.Path, file.RenamedTo, anchor.Path, anchor.Side, _yaml.Lines, line, message, data);
        }

        private YamlEntry? Find(string keyPath)
        {
            YamlNode? node = _yaml.Root;
            YamlEntry? entry = null;
            foreach (string segment in keyPath.Split('.'))
            {
                string[] parts = segment.Split('[', ']');
                entry = (node as YamlMapping)?.Entry(parts[0]);
                if (entry is null)
                    return null;
                node = entry.Value;
                if (parts.Length > 1)
                    node = (node as YamlSequence)?.Items.ElementAtOrDefault(int.Parse(parts[1], CultureInfo.InvariantCulture));
            }

            return entry;
        }
    }
}
