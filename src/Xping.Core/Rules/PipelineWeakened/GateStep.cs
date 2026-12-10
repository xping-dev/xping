// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>A key of a step or job that weakens it.</summary>
/// <param name="Slot">Whose key it is, for comparing the same key on both sides.</param>
/// <param name="Key">The key.</param>
/// <param name="Value">Its value, on one line.</param>
/// <param name="Line">The key's file line.</param>
internal sealed record StepKey(string Slot, string Key, string Value, int Line);

/// <summary>A masking construct around a test command (Spec 086 §5.5).</summary>
/// <param name="Construct">Its name.</param>
/// <param name="Text">The script line it is on.</param>
/// <param name="Line">The file line it is on.</param>
internal sealed record Masking(string Construct, string Text, int Line);

/// <summary>A test command of a step and what masks its exit code.</summary>
/// <param name="Command">The command.</param>
/// <param name="Masks">The masking constructs, one per name.</param>
internal sealed record StepCommand(TestCommand Command, IReadOnlyList<Masking> Masks);

/// <summary>A pipeline step (GitLab: a job) that runs a test command (Spec 086 §2).</summary>
/// <param name="Job">The job's name.</param>
/// <param name="Label">The step's name, else its command.</param>
/// <param name="Commands">Its test commands, in order; at least one.</param>
/// <param name="Allowed">The keys that let it fail without failing the build.</param>
/// <param name="Disabled">The first key that keeps it from running; null when none does.</param>
internal sealed record GateStep(
    string Job, string Label, IReadOnlyList<StepCommand> Commands, IReadOnlyList<StepKey> Allowed, StepKey? Disabled)
{
    /// <summary>The first command.</summary>
    public TestCommand Command => Commands[0].Command;

    /// <summary>The first command's runner.</summary>
    public string Runner => Command.Runner;
}

/// <summary>What the three providers' step readers share (Spec 086 §5.2).</summary>
internal static class StepReading
{
    /// <summary>The step that runs some scripts; null when none of them runs a test command.</summary>
    /// <param name="job">The job's name.</param>
    /// <param name="name">The step's name; null without one.</param>
    /// <param name="scripts">The scripts, run one after the other in one shell.</param>
    /// <param name="shell">That shell.</param>
    /// <param name="allowed">The keys that let it fail; null for one that doesn't.</param>
    /// <param name="disabled">The keys that keep it from running; null for one that doesn't.</param>
    public static GateStep? Scripted(
        string job, string? name, IEnumerable<YamlScalar> scripts, StepShell shell, IEnumerable<StepKey?> allowed, IEnumerable<StepKey?> disabled) =>
        Step(job, name, ExitCodeMasking.Commands([.. scripts.SelectMany(TestCommands.Read)], shell), allowed, disabled);

    /// <summary>The step that runs some test commands; null without one.</summary>
    /// <param name="job">The job's name.</param>
    /// <param name="name">The step's name; null without one.</param>
    /// <param name="commands">The commands.</param>
    /// <param name="allowed">The keys that let it fail; null for one that doesn't.</param>
    /// <param name="disabled">The keys that keep it from running; null for one that doesn't.</param>
    public static GateStep? Step(
        string job, string? name, IReadOnlyList<StepCommand> commands, IEnumerable<StepKey?> allowed, IEnumerable<StepKey?> disabled) =>
        commands.Count == 0
            ? null
            : new GateStep(
                job,
                string.IsNullOrWhiteSpace(name) ? commands[0].Command.Text : name,
                commands,
                [.. allowed.OfType<StepKey>()],
                disabled.OfType<StepKey>().FirstOrDefault());

    /// <summary>A key that is there and isn't literally false (§5.5).</summary>
    public static StepKey? NotFalse(YamlMapping? owner, string slot, string key) =>
        owner?.Entry(key) is { } entry && !PipelinePatterns.IsLiteralFalse(entry.Value.Scalar) ? KeyOf(slot, entry) : null;

    /// <summary>A condition that is literally false (§5.5).</summary>
    public static StepKey? FalseCondition(YamlMapping? owner, string slot, string key) =>
        owner?.Entry(key) is { } entry && PipelinePatterns.IsFalseCondition(entry.Value.Scalar) ? KeyOf(slot, entry) : null;

    /// <summary>An entry as a step key.</summary>
    public static StepKey KeyOf(string slot, YamlEntry entry) => new(slot, entry.Key, entry.Value.Render(), entry.Line);

    /// <summary>The mappings in a list.</summary>
    public static IEnumerable<YamlMapping> Mappings(YamlNode? node) =>
        (node as YamlSequence)?.Items.OfType<YamlMapping>() ?? [];
}
