// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>Which provider reads a pipeline file (Spec 086 §4.1).</summary>
internal enum PipelineKind
{
    /// <summary>A GitHub workflow.</summary>
    GitHubWorkflow,

    /// <summary>A GitHub composite action.</summary>
    GitHubAction,

    /// <summary>A GitLab CI file.</summary>
    GitLab,

    /// <summary>An Azure Pipelines file.</summary>
    Azure,
}

/// <summary>One side of a pipeline file (Spec 086 §2).</summary>
internal sealed class PipelineSide
{
    private PipelineSide(string path, LocationSide side, PipelineKind kind, PipelineYaml? yaml)
    {
        Path = path;
        Side = side;
        Kind = kind;
        Yaml = yaml;
        Steps = yaml?.Root is { } root ? Read(kind, root) : [];
    }

    /// <summary>The path on this side.</summary>
    public string Path { get; }

    /// <summary>Which side.</summary>
    public LocationSide Side { get; }

    /// <summary>The kind of file.</summary>
    public PipelineKind Kind { get; }

    /// <summary>The tree; null when the text was omitted.</summary>
    public PipelineYaml? Yaml { get; }

    /// <summary>Whether there is a tree to read.</summary>
    public bool IsReadable => Yaml is { IsUnreadable: false };

    /// <summary>The gate steps, in source order.</summary>
    public IReadOnlyList<GateStep> Steps { get; }

    /// <summary>
    /// Whether a step here may run on a pull request (§5.4). GitLab files and composite actions
    /// always count: nothing XP010 reads in them says otherwise.
    /// </summary>
    public bool RunsOnPullRequests => Kind switch
    {
        PipelineKind.GitHubWorkflow => PullRequestEvents().Count > 0,
        PipelineKind.Azure => !HasNoPullRequestTrigger,
        _ => true,
    };

    /// <summary>Whether an Azure file says <c>pr: none</c>.</summary>
    public bool HasNoPullRequestTrigger =>
        Yaml?.Root?.Text("pr") is { } pr && (string.Equals(pr, "none", StringComparison.OrdinalIgnoreCase) || PipelinePatterns.IsLiteralFalse(pr));

    /// <summary>The kind of file a path is, from that path alone.</summary>
    /// <param name="path">A repo-relative path.</param>
    /// <returns>The kind; null when no provider reads it.</returns>
    public static PipelineKind? KindOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (FileClassifier.BuiltInRole(path) != FileRole.Pipeline)
            return null;
        if (path.StartsWith(".github/workflows/", StringComparison.Ordinal))
            return PipelineKind.GitHubWorkflow;
        if (path.StartsWith(".github/actions/", StringComparison.Ordinal))
            return PipelineKind.GitHubAction;
        return path.StartsWith(".gitlab/", StringComparison.Ordinal) || path.EndsWith(".gitlab-ci.yml", StringComparison.Ordinal)
            ? PipelineKind.GitLab
            : PipelineKind.Azure;
    }

    /// <summary>Reads a side.</summary>
    /// <param name="path">The path on that side.</param>
    /// <param name="side">Which side.</param>
    /// <param name="kind">The kind of file.</param>
    /// <param name="text">The text; null when it was omitted.</param>
    public static PipelineSide Of(string path, LocationSide side, PipelineKind kind, string? text) =>
        new(path, side, kind, text is null ? null : PipelineYaml.Read(text, skipSpecHeader: kind == PipelineKind.GitLab));

    /// <summary>The events of §5.6 a GitHub workflow runs on.</summary>
    public IReadOnlyList<string> PullRequestEvents()
    {
        IEnumerable<string?> names = Yaml?.Root?["on"] switch
        {
            YamlScalar scalar => [scalar.Text],
            YamlSequence sequence => sequence.Items.Select(i => i.Scalar),
            YamlMapping mapping => mapping.Entries.Select(e => e.Key),
            _ => [],
        };
        return [.. PipelinePatterns.PullRequestEvents.Intersect(names.OfType<string>(), StringComparer.Ordinal)];
    }

    private static IReadOnlyList<GateStep> Read(PipelineKind kind, YamlMapping root) => kind switch
    {
        PipelineKind.GitHubWorkflow => GitHubSteps.OfWorkflow(root),
        PipelineKind.GitHubAction => GitHubSteps.OfAction(root),
        PipelineKind.GitLab => GitLabSteps.Of(root),
        _ => AzureSteps.Of(root),
    };
}
