// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Session.Models.Environments;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers;

/// <summary>
/// Where a command runs in CI (Spec 008 §3): read from the environment and, on GitHub, the event
/// file, with no network and no git. Unknown is <see langword="null"/>, never a guess. Holds no token.
/// </summary>
/// <remarks>
/// Outside a supported CI there is no context at all: commands run their local path.
/// </remarks>
public sealed record ProviderContext
{
    private readonly string _jobAttempt = "1";

    /// <summary>The CI provider.</summary>
    public required SessionCiProvider Provider { get; init; }

    /// <summary>The web root. Required for a usable context; when missing, XPD020 names the variable.</summary>
    public Uri? ServerUrl { get; init; }

    /// <summary>The API root: the only host <see cref="IProviderApi"/> may call.</summary>
    public Uri? ApiUrl { get; init; }

    /// <summary>The repository as the provider names it: <c>owner/name</c>, <c>group/sub/project</c>, <c>org/project/repo</c>.</summary>
    public string? Repository { get; init; }

    /// <summary>
    /// Whether the repository is hosted by the provider. <see langword="false"/> only on Azure DevOps
    /// building a repository outside Azure Repos: no provider API, comment or history remote for it.
    /// </summary>
    public bool RepositoryOnProvider { get; init; } = true;

    /// <summary>Azure DevOps only: the pipeline's project, which may differ from the repository's. Not stamped.</summary>
    public string? RunProject { get; init; }

    /// <summary>The kind of run.</summary>
    public required RunEvent Event { get; init; }

    /// <summary>The pipeline or workflow run id.</summary>
    public string? RunId { get; init; }

    /// <summary>The CI-level re-run number. GitHub only.</summary>
    public int? RunAttempt { get; init; }

    /// <summary>The job attempt (Spec 006 §5.1). Never empty: <c>"1"</c> when the provider has none.</summary>
    /// <exception cref="ArgumentException">Set to an empty or blank value.</exception>
    public string JobAttempt
    {
        get => _jobAttempt;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _jobAttempt = value;
        }
    }

    /// <summary>Azure DevOps only: the id of this job attempt, a GUID. Not stamped.</summary>
    public string? JobId { get; init; }

    /// <summary>When the run started, in UTC.</summary>
    public DateTimeOffset? RunStartedAt { get; init; }

    /// <summary>When this job started, in UTC.</summary>
    public DateTimeOffset? JobStartedAt { get; init; }

    /// <summary>The commit the provider says it checked out and tests; on GitHub and Azure DevOps PRs the merge commit.</summary>
    public string? CommitSha { get; init; }

    /// <summary>The branch the run belongs to; for pull requests the head branch. Never a tag.</summary>
    public string? Branch { get; init; }

    /// <summary>The repository's default branch, when known.</summary>
    public string? DefaultBranch { get; init; }

    /// <summary>The pull or merge request the run belongs to.</summary>
    public PullRequestRef? PullRequest { get; init; }

    /// <summary>Set only on a <see cref="RunEvent.WorkflowRun"/>: the run that triggered it.</summary>
    public TriggeringRunRef? TriggeringRun { get; init; }

    /// <summary>Where the provider says the pull request or merge queue entry starts.</summary>
    public DiffBase? DiffBase { get; init; }

    /// <summary>The job name and matrix leg.</summary>
    public JobIdentity Job { get; init; } = new();

    /// <summary>What the provider says about the runner.</summary>
    public RunnerFacts Runner { get; init; } = RunnerFacts.Unknown;

    /// <summary>Whether each credential is set. Never the value.</summary>
    public TokenPresence Tokens { get; init; } = TokenPresence.None;

    /// <summary>
    /// What Xping will try (§5). Derived by <see cref="ProviderCapabilities.From"/>, never set by a
    /// reader; <see cref="ProviderCapabilities.NotDerived"/> until then.
    /// </summary>
    public ProviderCapabilities Capabilities { get; init; } = ProviderCapabilities.NotDerived;

    /// <summary>
    /// Whether this run belongs to the default branch: <see langword="false"/> when the event never
    /// writes history, <see langword="null"/> when the branch or the default branch is unknown.
    /// </summary>
    public bool? IsDefaultBranchRun
    {
        get
        {
            if (Event is not (RunEvent.Push or RunEvent.Scheduled or RunEvent.Manual))
                return false;

            if (Branch is null || DefaultBranch is null)
                return null;

            return string.Equals(Branch, DefaultBranch, StringComparison.Ordinal);
        }
    }
}

/// <summary>The pull or merge request a run belongs to.</summary>
public sealed record PullRequestRef
{
    /// <summary>The longest title kept, in UTF-16 code units.</summary>
    public const int MaxTitleLength = 1024;

    /// <summary>The longest description kept, in UTF-16 code units.</summary>
    public const int MaxDescriptionLength = 65536;

    private readonly int _number;
    private readonly string? _title;
    private readonly string? _description;

    /// <summary>GitHub PR number, GitLab MR iid, Azure DevOps PR id. Positive.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to zero or less.</exception>
    public required int Number
    {
        get => _number;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _number = value;
        }
    }

    /// <summary>The target branch.</summary>
    public string? BaseBranch { get; init; }

    /// <summary>The source branch. Untrusted on fork PRs.</summary>
    public string? HeadBranch { get; init; }

    /// <summary>The PR's own head commit, not the merge commit.</summary>
    public string? HeadSha { get; init; }

    /// <summary>Whether the PR comes from a fork; <see langword="null"/> when unknown.</summary>
    public bool? IsFork { get; init; }

    /// <summary>The title. Untrusted; cut to <see cref="MaxTitleLength"/>, never inside a surrogate pair.</summary>
    public string? Title
    {
        get => _title;
        init => _title = ProviderText.Cut(value, MaxTitleLength);
    }

    /// <summary>The description. Untrusted; cut to <see cref="MaxDescriptionLength"/>, never inside a surrogate pair.</summary>
    public string? Description
    {
        get => _description;
        init => _description = ProviderText.Cut(value, MaxDescriptionLength);
    }

    /// <summary>The author, for Spec 050's authorship only. GitHub only; never stamped, logged or written.</summary>
    public PullRequestAuthor? Author { get; init; }
}

/// <summary>Who opened a pull request.</summary>
/// <param name="Login">The provider login.</param>
/// <param name="IsBot">Whether the provider marks the account as a bot.</param>
public sealed record PullRequestAuthor(string Login, bool IsBot);

/// <summary>The run that triggered a GitHub <c>workflow_run</c>, from the trusted event payload.</summary>
public sealed record TriggeringRunRef
{
    /// <summary>The triggering run's head commit.</summary>
    public string? HeadSha { get; init; }

    /// <summary>The triggering run's head repository, <c>owner/name</c>.</summary>
    public string? HeadRepository { get; init; }

    /// <summary>Whether the head repository is a fork; <see langword="null"/> when unknown.</summary>
    public bool? IsFork { get; init; }

    /// <summary>Whether the triggering run was a <c>pull_request</c> run.</summary>
    public bool IsPullRequest { get; init; }
}

/// <summary>Where the provider says a diff starts: a SHA, or only a ref when the provider gives no SHA.</summary>
/// <param name="Sha">The base commit.</param>
/// <param name="Ref">The base branch, e.g. <c>main</c>.</param>
public sealed record DiffBase(string? Sha, string? Ref);

/// <summary>Whether each credential is set in the job. Never the value (§7).</summary>
/// <param name="Api">The provider API token.</param>
/// <param name="HistoryWriter">The history writer token (<c>XPING_HISTORY_TOKEN</c>).</param>
public sealed record TokenPresence(bool Api, bool HistoryWriter)
{
    /// <summary>No credential set.</summary>
    public static TokenPresence None { get; } = new(Api: false, HistoryWriter: false);
}

/// <summary>What the provider says about the runner (Spec 024 §4.2).</summary>
/// <param name="Os">The operating system, where the provider has a variable for it.</param>
/// <param name="Arch">The architecture, where the provider has a variable for it.</param>
/// <param name="Image">The hosted image.</param>
/// <param name="Pool">The agent pool.</param>
/// <param name="Tags">Runner tags, sorted ordinal.</param>
/// <param name="Type">Who hosts the runner.</param>
/// <param name="Name">The runner's name. Sensitive: session only, never history or the check result.</param>
/// <remarks>TODO(spec 024): moves to <c>Xping.Session</c> with <c>EnvironmentCapture</c>.</remarks>
public sealed record RunnerFacts(
    RunnerOs? Os,
    RunnerArch? Arch,
    string? Image,
    string? Pool,
    IReadOnlyList<string>? Tags,
    RunnerType? Type,
    string? Name)
{
    /// <summary>Nothing known.</summary>
    public static RunnerFacts Unknown { get; } = new(null, null, null, null, null, null, null);
}
