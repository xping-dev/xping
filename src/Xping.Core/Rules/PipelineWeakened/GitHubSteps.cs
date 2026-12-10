// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>The gate steps of a GitHub workflow or composite action (Spec 086 §5.2).</summary>
internal static class GitHubSteps
{
    private const string ContinueOnError = "continue-on-error";

    /// <summary>The gate steps of a workflow.</summary>
    /// <param name="root">The file's root.</param>
    public static IReadOnlyList<GateStep> OfWorkflow(YamlMapping root)
    {
        List<GateStep> steps = [];
        foreach (YamlEntry entry in (root["jobs"] as YamlMapping)?.Entries ?? [])
        {
            if (entry.Value is not YamlMapping job)
                continue;

            string? shell = DefaultShell(job) ?? DefaultShell(root);
            Read(steps, entry.Key, job, job["steps"], shell is null ? StepShell.GitHubDefault(job["runs-on"]) : StepShell.GitHub(shell));
        }

        return steps;
    }

    /// <summary>The gate steps of a composite action.</summary>
    /// <param name="root">The file's root.</param>
    public static IReadOnlyList<GateStep> OfAction(YamlMapping root)
    {
        List<GateStep> steps = [];
        Read(steps, "runs", job: null, (root["runs"] as YamlMapping)?["steps"], StepShell.GitHubDefault(runsOn: null));
        return steps;
    }

    private static string? DefaultShell(YamlMapping owner) =>
        ((owner["defaults"] as YamlMapping)?["run"] as YamlMapping)?.Text("shell");

    private static void Read(List<GateStep> steps, string name, YamlMapping? job, YamlNode? list, StepShell defaultShell)
    {
        foreach (YamlMapping step in StepReading.Mappings(list))
        {
            if (step["run"] is not YamlScalar run)
                continue;

            GateStep? gate = StepReading.Scripted(
                name,
                step.Text("name"),
                [run],
                step.Text("shell") is { } shell ? StepShell.GitHub(shell) : defaultShell,
                [StepReading.NotFalse(step, "step", ContinueOnError), StepReading.NotFalse(job, "job", ContinueOnError)],
                [StepReading.FalseCondition(step, "step", "if"), StepReading.FalseCondition(job, "job", "if")]);
            if (gate is not null)
                steps.Add(gate);
        }
    }
}
