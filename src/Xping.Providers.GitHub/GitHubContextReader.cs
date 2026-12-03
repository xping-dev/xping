// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.Core.Runs;
using Xping.Providers.Environment;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Providers.GitHub;

/// <summary>
/// Reads a GitHub Actions context (Spec 008 §4) from the runner's variables and the event file.
/// Pure: no git, no network.
/// </summary>
internal static partial class GitHubContextReader
{
    private const string EventPath = "GITHUB_EVENT_PATH";

    /// <summary>Reads the context.</summary>
    /// <param name="variables">The environment.</param>
    /// <returns>The context, without capabilities, and at most one XPD020.</returns>
    public static ProviderContextRead Read(IEnvironmentVariableProvider variables)
    {
        var env = new ProviderEnvironment(variables);
        string? eventName = env.Required("GITHUB_EVENT_NAME");
        bool isPullRequestEvent = eventName is "pull_request" or "pull_request_target";
        bool isBranchRef = string.Equals(env.Required("GITHUB_REF_TYPE"), "branch", StringComparison.Ordinal);
        RunEvent runEvent = EventOf(eventName, isBranchRef);

        GitHubEventPayload? payload = ReadPayload(env);
        RunContext run = env.Run(CiProvider.GitHub, "GITHUB_RUN_ATTEMPT");

        string? branch = isPullRequestEvent
            ? env.Required("GITHUB_HEAD_REF")
            : isBranchRef ? env.Required("GITHUB_REF_NAME") : null;

        var context = new ProviderContext
        {
            Provider = CiProvider.GitHub,
            ServerUrl = env.Url("GITHUB_SERVER_URL"),
            ApiUrl = env.Url("GITHUB_API_URL"),
            Repository = env.Required("GITHUB_REPOSITORY"),
            Event = runEvent,
            RunId = run.RunId,
            RunAttempt = run.RunAttempt,
            JobAttempt = run.RunAttempt?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "1",

            // pull_request_target checks out what the workflow picks; workflow_run tests nothing.
            CommitSha = eventName is "pull_request_target" or "workflow_run" ? null : env.Sha("GITHUB_SHA"),
            Branch = branch,

            // Scheduled workflows run only on the default branch.
            DefaultBranch = Trimmed(payload?.DefaultBranch) ?? (runEvent == RunEvent.Scheduled ? branch : null),
            Job = JobOf(env),
            Runner = RunnerOf(env),
            Tokens = GitHubAdapter.Secrets(variables).Presence,
        };

        context = eventName switch
        {
            "pull_request" or "pull_request_target" => WithPullRequest(context, env, payload),
            "merge_group" => WithMergeGroup(context, env, payload),
            "workflow_run" => WithWorkflowRun(context, env, payload),
            _ => context,
        };

        return new ProviderContextRead(context, env.Diagnostics(CiProvider.GitHub));
    }

    /// <summary>The workflow file of <c>GITHUB_WORKFLOW_REF</c> (Spec 024 §5.1): <c>owner/repo/.github/workflows/ci.yml@ref</c> → <c>ci.yml</c>.</summary>
    internal static string? WorkflowFile(string? workflowRef)
    {
        string? value = ProviderEnvironment.Trimmed(workflowRef);
        if (value is null)
            return null;

        // Branch names may contain '@'; workflow paths don't.
        int at = value.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0)
            value = value[..at];

        // owner/repo/
        int slash = value.IndexOf('/', StringComparison.Ordinal);
        slash = slash < 0 ? -1 : value.IndexOf('/', slash + 1);
        if (slash < 0)
            return null;
        value = value[(slash + 1)..];

        const string workflows = ".github/workflows/";
        if (value.StartsWith(workflows, StringComparison.Ordinal))
            value = value[workflows.Length..];
        return ProviderEnvironment.Trimmed(value);
    }

    private static RunEvent EventOf(string? eventName, bool isBranchRef) => eventName switch
    {
        "pull_request" or "pull_request_target" => RunEvent.PullRequest,
        "merge_group" => RunEvent.MergeQueue,
        "push" when isBranchRef => RunEvent.Push,
        "schedule" => RunEvent.Scheduled,
        "workflow_dispatch" => RunEvent.Manual,
        "workflow_run" => RunEvent.WorkflowRun,
        _ => RunEvent.Other,
    };

    private static GitHubEventPayload? ReadPayload(ProviderEnvironment env)
    {
        string? path = env.Required(EventPath);
        if (path is null)
            return null;

        GitHubEventPayload? payload = GitHubEventPayload.Read(path);
        if (payload is null)
            env.Incomplete(EventPath);
        return payload;
    }

    private static ProviderContext WithPullRequest(ProviderContext context, ProviderEnvironment env, GitHubEventPayload? payload)
    {
        string? baseBranch = env.Required("GITHUB_BASE_REF");
        GitHubEventPayload.EventPullRequest? pr = payload?.PullRequest;
        if (payload is not null && pr is null)
            env.Incomplete(EventPath + " (pull_request)");

        string? baseSha = pr is null ? null : Sha(env, pr.BaseSha, "pull_request.base.sha");
        DiffBase? diffBase = baseSha is null && baseBranch is null ? null : new DiffBase(baseSha, baseBranch);
        if (pr is null)
            return context with { DiffBase = diffBase };

        int? number = ProviderEnvironment.PositiveNumber(pr.Number);
        if (number is null)
        {
            env.Incomplete(EventPath + " (pull_request.number)");
            return context with { DiffBase = diffBase };
        }

        return context with
        {
            PullRequest = new PullRequestRef
            {
                Number = number.Value,
                BaseBranch = baseBranch,
                HeadBranch = context.Branch,
                HeadSha = Sha(env, pr.HeadSha, "pull_request.head.sha"),
                IsFork = pr.HeadRepositoryDeleted ? true : IsFork(pr.HeadRepository, pr.BaseRepository),
                Title = pr.Title,
                Description = pr.Body,
                Author = AuthorOf(pr),
            },
            DiffBase = diffBase,
        };
    }

    private static ProviderContext WithMergeGroup(ProviderContext context, ProviderEnvironment env, GitHubEventPayload? payload)
    {
        GitHubEventPayload.EventMergeGroup? group = payload?.MergeGroup;
        if (payload is not null && group is null)
            env.Incomplete(EventPath + " (merge_group)");

        if (group is null)
            return context;

        string? baseSha = Sha(env, group.BaseSha, "merge_group.base_sha");
        string? baseRef = ProviderEnvironment.BranchOf(group.BaseRef);
        return baseSha is null && baseRef is null ? context : context with { DiffBase = new DiffBase(baseSha, baseRef) };
    }

    private static ProviderContext WithWorkflowRun(ProviderContext context, ProviderEnvironment env, GitHubEventPayload? payload)
    {
        GitHubEventPayload.EventWorkflowRun? run = payload?.WorkflowRun;
        if (run is null)
        {
            if (payload is not null)
                env.Incomplete(EventPath + " (workflow_run)");
            return context;
        }

        string? headSha = Sha(env, run.HeadSha, "workflow_run.head_sha");
        bool? isFork = run.HeadRepositoryDeleted ? true : IsFork(run.HeadRepository, payload!.RepositoryFullName ?? run.Repository);
        var triggering = new TriggeringRunRef
        {
            HeadSha = headSha,
            HeadRepository = Trimmed(run.HeadRepository),
            IsFork = isFork,
            IsPullRequest = string.Equals(run.Event, "pull_request", StringComparison.Ordinal),
        };

        // GitHub fills pull_requests by branch name and leaves it empty for forks: only one entry is taken.
        PullRequestRef? pullRequest = null;
        if (run.PullRequests.Count == 1)
        {
            GitHubEventPayload.EventRunPullRequest entry = run.PullRequests[0];
            int? number = ProviderEnvironment.PositiveNumber(entry.Number);
            if (number is null)
                env.Incomplete(EventPath + " (workflow_run.pull_requests[0].number)");
            else
            {
                pullRequest = new PullRequestRef
                {
                    Number = number.Value,
                    BaseBranch = Trimmed(entry.BaseRef),
                    HeadBranch = Trimmed(entry.HeadRef),
                    HeadSha = headSha,
                    IsFork = isFork,
                };
            }
        }

        return context with { TriggeringRun = triggering, PullRequest = pullRequest };
    }

    // true when either side differs; a deleted fork is handled by the caller.
    private static bool? IsFork(string? head, string? @base)
    {
        head = Trimmed(head);
        @base = Trimmed(@base);
        return head is null || @base is null ? null : !string.Equals(head, @base, StringComparison.Ordinal);
    }

    private static PullRequestAuthor? AuthorOf(GitHubEventPayload.EventPullRequest pr)
    {
        // Spec 050 §3.2: only a well-formed login, else null without XPD020.
        string? login = pr.UserLogin;
        return login is not null && LoginShape().IsMatch(login)
            ? new PullRequestAuthor(login, string.Equals(pr.UserType, "Bot", StringComparison.Ordinal))
            : null;
    }

    private static string? Sha(ProviderEnvironment env, string? value, string field)
    {
        if (Trimmed(value) is null)
            return env.Incomplete(EventPath + " (" + field + ")");
        return ProviderEnvironment.ShaOf(value) ?? env.Incomplete(EventPath + " (" + field + ")");
    }

    // TODO(spec 024): EnvironmentCapture.ReadJob in Xping.Session, shared with the SDK.
    private static JobIdentity JobOf(ProviderEnvironment env)
    {
        string? job = env.Text("GITHUB_JOB");
        string? workflow = WorkflowFile(env.Text("GITHUB_WORKFLOW_REF")) ?? env.Text("GITHUB_WORKFLOW");
        return new JobIdentity { Name = job is null || workflow is null ? null : workflow + ":" + job };
    }

    // TODO(spec 024): EnvironmentCapture.ReadRunner in Xping.Session, shared with the SDK.
    private static RunnerFacts RunnerOf(ProviderEnvironment env) => new(
        Os: env.Text("RUNNER_OS") switch
        {
            "Linux" => RunnerOs.Linux,
            "Windows" => RunnerOs.Windows,
            "macOS" => RunnerOs.MacOS,
            _ => null,
        },
        Arch: env.Text("RUNNER_ARCH") switch
        {
            "X64" => RunnerArch.X64,
            "X86" => RunnerArch.X86,
            "ARM64" => RunnerArch.Arm64,
            "ARM" => RunnerArch.Arm,
            _ => null,
        },
        Image: env.Text("ImageOS"),
        Pool: null,
        Tags: null,
        Type: env.Text("RUNNER_ENVIRONMENT") switch
        {
            "github-hosted" => RunnerType.Hosted,
            "self-hosted" => RunnerType.SelfHosted,
            _ => null,
        },
        Name: env.Text("RUNNER_NAME"));

    private static string? Trimmed(string? value) => ProviderEnvironment.Trimmed(value);

    // Spec 050 §3.2. Enterprise Managed Users have '_'.
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,100}(?:\[bot\])?$", RegexOptions.CultureInvariant)]
    private static partial Regex LoginShape();
}
