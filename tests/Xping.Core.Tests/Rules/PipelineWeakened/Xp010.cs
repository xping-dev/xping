// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Rules.PipelineWeakened;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>XP010's cases (Spec 086 §12): changed files by hand.</summary>
internal static class Xp010
{
    public const string Workflow = ".github/workflows/ci.yml";
    public const string GitLabCi = ".gitlab-ci.yml";
    public const string AzurePipelines = "azure-pipelines.yml";

    public static PipelineWeakenedRule Rule { get; } = new();

    /// <summary>Evaluates XP010, with Spec 004 §8's three harness checks on the same inputs.</summary>
    public static IReadOnlyList<Finding> Run(params ChangedFile[] files)
    {
        RuleInputs inputs = new(ChangedFiles: files);
        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
        return RuleHarness.Evaluate(Rule, inputs);
    }

    public static string[] Kinds(IEnumerable<Finding> findings) => [.. findings.Select(f => f.Evidence[0].Kind)];

    public static ChangedFile Modified(string path, string old, string @new) => Pair(path, null, FileChangeStatus.Modified, old, @new);

    public static ChangedFile Added(string path, string text) => Pair(path, null, FileChangeStatus.Added, null, text);

    public static ChangedFile Deleted(string path, string text) => Pair(path, null, FileChangeStatus.Deleted, text, null);

    public static ChangedFile Renamed(string oldPath, string path, string old, string @new) => Pair(path, oldPath, FileChangeStatus.Renamed, old, @new);

    /// <summary>A workflow modified on both sides.</summary>
    public static IReadOnlyList<Finding> GitHub(string old, string @new) => Run(Modified(Workflow, old, @new));

    public static IReadOnlyList<Finding> GitLab(string old, string @new) => Run(Modified(GitLabCi, old, @new));

    public static IReadOnlyList<Finding> Azure(string old, string @new) => Run(Modified(AzurePipelines, old, @new));

    /// <summary>A workflow with one step that runs <paramref name="script"/>, in the job <c>test</c>.</summary>
    /// <param name="script">The script's lines.</param>
    /// <param name="step">Lines of YAML for the step's other keys.</param>
    /// <param name="job">Lines of YAML for the job's other keys.</param>
    /// <param name="runsOn">The job's runner.</param>
    /// <param name="on">The workflow's events.</param>
    public static string Job(string script, string step = "", string job = "", string runsOn = "ubuntu-latest", string on = "pull_request") =>
        $"on: {on}\njobs:\n  test:\n    runs-on: {runsOn}\n{Indent(job, 4)}    steps:\n      - run: |\n{Indent(script, 10)}{Indent(step, 8)}";

    /// <summary>The kinds found when a workflow's script changes.</summary>
    public static string[] GitHubScript(string old, string @new, string step = "", string runsOn = "ubuntu-latest") =>
        Kinds(GitHub(Job(old, step, runsOn: runsOn), Job(@new, step, runsOn: runsOn)));

    /// <summary>The kinds found when an Azure step's script changes.</summary>
    public static string[] AzureScript(string key, string old, string @new) =>
        Kinds(Azure($"steps:\n  - {key}: |\n{Indent(old, 6)}", $"steps:\n  - {key}: |\n{Indent(@new, 6)}"));

    /// <summary>The kinds found when a GitLab job's script changes.</summary>
    public static string[] GitLabScript(string old, string @new) =>
        Kinds(GitLab($"test:\n  script:\n    - |\n{Indent(old, 6)}", $"test:\n  script:\n    - |\n{Indent(@new, 6)}"));

    /// <summary>The masking construct of the only finding; null when there is none.</summary>
    public static string? Construct(IReadOnlyList<Finding> findings) =>
        findings.Count == 0 ? null : Assert.Single(findings).Evidence.Single().Data["construct"].TextValue;

    public static string Text(Evidence item, string key) => item.Data[key].TextValue;

    private static string Indent(string lines, int by) =>
        lines.Length == 0 ? string.Empty : string.Concat(lines.Split('\n').Select(l => new string(' ', by) + l + "\n"));

    private static ChangedFile Pair(string path, string? oldPath, FileChangeStatus status, string? old, string? @new) =>
        new(
            new SourceFilePair(path, oldPath, status, "other", old, @new, SameContent: old is not null && string.Equals(old, @new, StringComparison.Ordinal)),
            FileClassifier.BuiltInRole(oldPath ?? path) ?? FileClassifier.BuiltInRole(path) ?? FileRole.Production);
}
