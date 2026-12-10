// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>The gate steps of an Azure Pipelines file (Spec 086 §5.2).</summary>
internal static class AzureSteps
{
    private const string ContinueOnError = "continueOnError";

    private static readonly string[] InlineKeys = ["script", "bash", "pwsh", "powershell"];

    /// <summary>The gate steps of a file.</summary>
    /// <param name="root">The file's root.</param>
    public static IReadOnlyList<GateStep> Of(YamlMapping root)
    {
        List<GateStep> steps = [];
        Read(steps, stage: null, job: null, root["steps"]);
        foreach (YamlMapping job in StepReading.Mappings(root["jobs"]))
            Read(steps, stage: null, job, job["steps"]);
        foreach (YamlMapping stage in StepReading.Mappings(root["stages"]))
        {
            foreach (YamlMapping job in StepReading.Mappings(stage["jobs"]))
                Read(steps, stage, job, job["steps"]);
        }

        return steps;
    }

    private static void Read(List<GateStep> steps, YamlMapping? stage, YamlMapping? job, YamlNode? list)
    {
        string name = string.Join('/', new[] { stage?.Text("stage"), job?.Text("job") }.Where(n => !string.IsNullOrEmpty(n)));
        foreach (YamlMapping step in StepReading.Mappings(list))
        {
            StepKey?[] allowed = [StepReading.NotFalse(step, "step", ContinueOnError), StepReading.NotFalse(job, "job", ContinueOnError)];
            StepKey?[] disabled =
            [
                step.Entry("enabled") is { } enabled && PipelinePatterns.IsLiteralFalse(enabled.Value.Scalar) ? StepReading.KeyOf("step", enabled) : null,
                StepReading.FalseCondition(step, "step", "condition"),
                StepReading.FalseCondition(job, "job", "condition"),
                StepReading.FalseCondition(stage, "stage", "condition"),
            ];

            string? label = step.Text("displayName");
            string? key = InlineKeys.FirstOrDefault(k => step[k] is YamlScalar);
            GateStep? gate = null;
            if (key is not null)
            {
                StepShell shell = key is "script" or "bash" ? StepShell.AzureBash : StepShell.PowerShell;
                gate = StepReading.Scripted(name, label, [(YamlScalar)step[key]!], shell, allowed, disabled);
            }
            else if (Task(step) is { } task)
            {
                gate = StepReading.Step(name, label, [new StepCommand(task, [])], allowed, disabled);
            }

            if (gate is not null)
                steps.Add(gate);
        }
    }

    // A task runs no shell: nothing masks its exit code, and its arguments have no operators.
    private static TestCommand? Task(YamlMapping step)
    {
        if (step.Entry("task") is not { Value.Scalar: { } task } entry)
            return null;

        YamlMapping? inputs = step["inputs"] as YamlMapping;
        if (string.Equals(task, "DotNetCoreCLI@2", StringComparison.OrdinalIgnoreCase)
            && string.Equals(inputs?.Text("command"), "test", StringComparison.Ordinal))
        {
            YamlEntry? arguments = inputs!.Entry("arguments");
            string text = arguments?.Value.Scalar ?? string.Empty;
            return new TestCommand("dotnet", TestCommands.Collapse("dotnet test " + text), TestCommands.WordsOf(text), arguments?.Line ?? entry.Line);
        }

        if (string.Equals(task, "VSTest@2", StringComparison.OrdinalIgnoreCase) || string.Equals(task, "VSTest@3", StringComparison.OrdinalIgnoreCase))
        {
            YamlEntry? filter = inputs?.Entry(PipelinePatterns.VsTestTaskFilter);
            string value = TestCommands.Collapse(filter?.Value.Scalar ?? string.Empty);
            return value.Length == 0
                ? new TestCommand("vstest", "VSTest", [], entry.Line)
                : new TestCommand("vstest", "VSTest", [$"{PipelinePatterns.VsTestTaskFilter}={value}"], filter!.Line);
        }

        return null;
    }
}
