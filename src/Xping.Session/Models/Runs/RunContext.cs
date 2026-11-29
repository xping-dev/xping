// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Models.Runs;

/// <summary>
/// Where a session came from in CI (Spec 001 §3.2). Filled from the provider context; the CLI's
/// values win over the file's. No job fields: the job is part of the environment.
/// </summary>
public sealed record RunContext
{
    /// <summary>The CI provider.</summary>
    public required CiProvider Provider { get; init; }

    /// <summary>The repository as the provider names it: <c>owner/name</c>, <c>group/sub/project</c>, <c>org/project/repo</c>.</summary>
    public string? Repository { get; init; }

    /// <summary>The provider's pipeline or workflow run id. A string: not every provider's ids are numeric-safe.</summary>
    public string? RunId { get; init; }

    /// <summary>The CI-level re-run number ("Re-run failed jobs"), from 1.</summary>
    public int? RunAttempt { get; init; }

    /// <summary>
    /// The commit actually checked out and tested. On GitHub pull requests that is the merge commit.
    /// </summary>
    public string? CommitSha { get; init; }

    /// <summary>The branch the run belongs to; for pull requests, the head branch.</summary>
    public string? Branch { get; init; }

    /// <summary>The pull request the run built, if any.</summary>
    public PullRequestInfo? PullRequest { get; init; }
}

/// <summary>
/// The pull or merge request a run built. No author: authorship comes from the provider API at
/// check time.
/// </summary>
public sealed record PullRequestInfo
{
    /// <summary>The pull or merge request number.</summary>
    public required int Number { get; init; }

    /// <summary>The target branch, e.g. <c>main</c>.</summary>
    public string? BaseBranch { get; init; }

    /// <summary>The source branch.</summary>
    public string? HeadBranch { get; init; }
}

/// <summary>A CI provider Xping supports.</summary>
public enum CiProvider
{
    /// <summary>GitHub Actions.</summary>
    GitHub,

    /// <summary>GitLab CI.</summary>
    GitLab,

    /// <summary>Azure Pipelines.</summary>
    AzureDevOps,
}
