// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>The gate steps of a GitLab CI file: its jobs (Spec 086 §5.2).</summary>
internal static class GitLabSteps
{
    // GitLab's own limit on `extends` levels. It also ends a cycle.
    private const int MaxLevels = 11;

    private static readonly HashSet<string> NotJobs = new(StringComparer.Ordinal)
    {
        "default", "include", "stages", "variables", "workflow", "image", "services", "cache",
        "before_script", "after_script", "types", "spec",
    };

    // The job keys read. `extends` merges mappings deeply, but whole values are enough here: these
    // are lists and scalars, or (`allow_failure`) a mapping whose presence is all that counts.
    private static readonly string[] Keys = ["before_script", "script", "allow_failure", "when", "rules"];

    /// <summary>The gate steps of a file.</summary>
    /// <param name="root">The file's root.</param>
    public static IReadOnlyList<GateStep> Of(YamlMapping root)
    {
        Dictionary<(string, int), Dictionary<string, YamlEntry>> resolved = [];
        List<GateStep> steps = [];
        foreach (YamlEntry entry in root.Entries)
        {
            if (entry.Key.StartsWith('.') || NotJobs.Contains(entry.Key) || entry.Value is not YamlMapping)
                continue;

            Dictionary<string, YamlEntry> job = Resolve(root, entry.Key, 0, resolved);
            YamlNode? before = Value(job, "before_script") ?? (root["default"] as YamlMapping)?["before_script"];
            GateStep? step = StepReading.Scripted(
                entry.Key,
                name: null,
                Scripts(before).Concat(Scripts(Value(job, "script"))),
                StepShell.GitLab,
                [Allowed(job)],
                [Disabled(job)]);
            if (step is not null)
                steps.Add(step);
        }

        return steps;
    }

    private static YamlNode? Value(Dictionary<string, YamlEntry> job, string key) => job.GetValueOrDefault(key)?.Value;

    // One result per job and level, so a parent shared by many jobs is read once.
    private static Dictionary<string, YamlEntry> Resolve(
        YamlMapping root, string name, int level, Dictionary<(string, int), Dictionary<string, YamlEntry>> resolved)
    {
        if (resolved.TryGetValue((name, level), out Dictionary<string, YamlEntry>? known))
            return known;

        YamlMapping job = (YamlMapping)root[name]!;
        Dictionary<string, YamlEntry> result = new(StringComparer.Ordinal);
        if (level < MaxLevels)
        {
            foreach (string parent in Parents(job["extends"]).Where(p => root[p] is YamlMapping))
            {
                foreach ((string key, YamlEntry value) in Resolve(root, parent, level + 1, resolved))
                    result[key] = value;
            }
        }

        foreach (string key in Keys)
        {
            if (job.Entry(key) is { } own)
                result[key] = own;
        }

        resolved[(name, level)] = result;
        return result;
    }

    // In order; of a parent named twice only the last counts, as merging it again changes nothing.
    private static IEnumerable<string> Parents(YamlNode? extends) => extends switch
    {
        YamlScalar { IsReference: false } scalar => [scalar.Text],
        YamlSequence { IsReference: false } list =>
            Enumerable.Reverse(list.Items).Select(i => i.Scalar).OfType<string>().Distinct(StringComparer.Ordinal).Reverse(),
        _ => [],
    };

    // Nested lists are flattened; a !reference is unknown, so it is skipped.
    private static IEnumerable<YamlScalar> Scripts(YamlNode? node) => node switch
    {
        { IsReference: true } => [],
        YamlScalar scalar => [scalar],
        YamlSequence sequence => sequence.Items.SelectMany(Scripts),
        _ => [],
    };

    private static StepKey? Allowed(Dictionary<string, YamlEntry> job)
    {
        IEnumerable<YamlEntry?> entries = StepReading.Mappings(Value(job, "rules"))
            .Select(r => r.Entry("allow_failure"))
            .Prepend(job.GetValueOrDefault("allow_failure"));
        YamlEntry? allowed = entries.OfType<YamlEntry>().FirstOrDefault(e => !PipelinePatterns.IsLiteralFalse(e.Value.Scalar));
        return allowed is null ? null : StepReading.KeyOf("job", allowed);
    }

    private static StepKey? Disabled(Dictionary<string, YamlEntry> job)
    {
        if (job.GetValueOrDefault("when") is { } when && IsOff(when.Value))
            return StepReading.KeyOf("job", when);
        return job.GetValueOrDefault("rules") is { Value: YamlSequence { Items.Count: > 0 } rules } entry
            && rules.Items.All(r => r is YamlMapping rule && IsOff(rule["when"]))
            ? StepReading.KeyOf("job", entry)
            : null;
    }

    private static bool IsOff(YamlNode? when) => when?.Scalar is "never" or "manual";
}
