// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Runs;
using Xping.Providers.Environment;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Providers.GitLab;

/// <summary>Reads a GitLab CI context (Spec 008 §4) from the job's variables. Pure: no git, no network.</summary>
internal static class GitLabContextReader
{
    /// <summary>Reads the context.</summary>
    /// <param name="variables">The environment.</param>
    /// <returns>The context, without capabilities, and at most one XPD020.</returns>
    public static ProviderContextRead Read(IEnvironmentVariableProvider variables)
    {
        var env = new ProviderEnvironment(variables);

        // Set on MR pipelines, merge trains and child pipelines GitLab passes the MR variables down to.
        bool isMergeRequest = env.Text("CI_MERGE_REQUEST_IID") is not null;
        RunEvent runEvent = EventOf(env, isMergeRequest);
        RunContext run = env.Run(CiProvider.GitLab);
        string? commitSha = env.Sha("CI_COMMIT_SHA");

        var context = new ProviderContext
        {
            Provider = CiProvider.GitLab,
            ServerUrl = env.Url("CI_SERVER_URL"),
            ApiUrl = env.Url("CI_API_V4_URL"),

            // A fork MR's pipeline may run in the fork, where CI_PROJECT_PATH is the fork: name the target.
            Repository = isMergeRequest ? env.Required("CI_MERGE_REQUEST_PROJECT_PATH") : env.Required("CI_PROJECT_PATH"),
            Event = runEvent,
            RunId = run.RunId,
            JobAttempt = env.Required("CI_JOB_ID") ?? "1",
            RunStartedAt = env.Time("CI_PIPELINE_CREATED_AT"),
            JobStartedAt = env.Time("CI_JOB_STARTED_AT"),
            CommitSha = commitSha,
            Branch = isMergeRequest ? env.Required("CI_MERGE_REQUEST_SOURCE_BRANCH_NAME") : env.Text("CI_COMMIT_BRANCH"),

            // In the fork, the default branch is the fork's: unknown is safer than wrong.
            DefaultBranch = GitLabAdapter.InFork(variables) ? null : env.Required("CI_DEFAULT_BRANCH"),
            Job = JobOf(env),
            Runner = RunnerOf(env),
            Tokens = GitLabAdapter.Secrets(variables).Presence,
        };

        if (isMergeRequest)
            context = WithMergeRequest(context, env, commitSha);

        return new ProviderContextRead(context, env.Diagnostics(CiProvider.GitLab));
    }

    /// <summary>
    /// Splits <c>CI_JOB_NAME</c> into the job and its matrix leg (Spec 024 §5.2): the
    /// <c> i/n</c> shard suffix of a <c>parallel</c> job is dropped, a <c>[…]</c> suffix is the leg.
    /// </summary>
    internal static JobIdentity JobOf(string? jobName, string? nodeIndex, string? nodeTotal)
    {
        string? name = ProviderEnvironment.Trimmed(jobName);
        if (name is null)
            return new JobIdentity();

        // Only the exact suffix of this node: a job named "build 1/2" without parallel keeps its name.
        if (ProviderEnvironment.Trimmed(nodeIndex) is { } index && ProviderEnvironment.Trimmed(nodeTotal) is { } total)
        {
            string shard = " " + index + "/" + total;
            if (name.EndsWith(shard, StringComparison.Ordinal))
                name = name[..^shard.Length].TrimEnd();
        }

        if (name.EndsWith(']') && name.LastIndexOf(" [", StringComparison.Ordinal) is var open and > 0)
        {
            string? leg = ProviderEnvironment.Trimmed(name[(open + 2)..^1]);
            string? job = ProviderEnvironment.Trimmed(name[..open].TrimEnd(':'));
            return new JobIdentity { Name = job, MatrixLeg = leg };
        }

        return new JobIdentity { Name = ProviderEnvironment.Trimmed(name) };
    }

    private static RunEvent EventOf(ProviderEnvironment env, bool isMergeRequest)
    {
        string? source = env.Required("CI_PIPELINE_SOURCE");

        // A child pipeline with the MR variables reads as its MR (Spec 049 §4.1).
        if (isMergeRequest && source is "merge_request_event" or "parent_pipeline")
        {
            return string.Equals(env.Text("CI_MERGE_REQUEST_EVENT_TYPE"), "merge_train", StringComparison.Ordinal)
                ? RunEvent.MergeQueue
                : RunEvent.PullRequest;
        }

        if (env.Text("CI_COMMIT_TAG") is not null)
            return RunEvent.Other;

        return source switch
        {
            "push" => RunEvent.Push,
            "schedule" => RunEvent.Scheduled,
            "web" or "api" or "trigger" => RunEvent.Manual,
            _ => RunEvent.Other,
        };
    }

    private static ProviderContext WithMergeRequest(ProviderContext context, ProviderEnvironment env, string? commitSha)
    {
        string? target = env.Required("CI_MERGE_REQUEST_TARGET_BRANCH_NAME");
        string? diffBaseSha = env.Sha("CI_MERGE_REQUEST_DIFF_BASE_SHA");
        context = context with
        {
            DiffBase = diffBaseSha is null && target is null ? null : new DiffBase(diffBaseSha, target),
        };

        int? number = env.Number("CI_MERGE_REQUEST_IID");
        if (number is null)
            return context;

        string? sourceProject = env.Text("CI_MERGE_REQUEST_SOURCE_PROJECT_ID");
        string? targetProject = env.Text("CI_MERGE_REQUEST_PROJECT_ID");
        return context with
        {
            PullRequest = new PullRequestRef
            {
                Number = number.Value,
                BaseBranch = target,
                HeadBranch = context.Branch,

                // Set only on merged-results pipelines; otherwise the pipeline tests the head itself.
                HeadSha = env.Sha("CI_MERGE_REQUEST_SOURCE_BRANCH_SHA", required: false) ?? commitSha,
                IsFork = sourceProject is null || targetProject is null
                    ? null
                    : !string.Equals(sourceProject, targetProject, StringComparison.Ordinal),

                // GitLab cuts the description at 2 700 characters; used as is (Spec 049 §4.2).
                Title = env.Text("CI_MERGE_REQUEST_TITLE"),
                Description = env.Text("CI_MERGE_REQUEST_DESCRIPTION"),
            },
        };
    }

    // TODO(spec 024): EnvironmentCapture.ReadJob in Xping.Session, shared with the SDK.
    private static JobIdentity JobOf(ProviderEnvironment env) =>
        JobOf(env.Text("CI_JOB_NAME"), env.Text("CI_NODE_INDEX"), env.Text("CI_NODE_TOTAL"));

    // TODO(spec 024): EnvironmentCapture.ReadRunner in Xping.Session, shared with the SDK.
    // OS and architecture come from the process: GitLab's are the runner manager's (Spec 024 §4.2).
    private static RunnerFacts RunnerOf(ProviderEnvironment env) => RunnerFacts.Unknown with
    {
        Tags = TagsOf(env),
        Name = env.Text("CI_RUNNER_DESCRIPTION"),
    };

    private static List<string>? TagsOf(ProviderEnvironment env)
    {
        const string variable = "CI_RUNNER_TAGS";
        string? json = env.Text(variable);
        if (json is null)
            return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                env.Incomplete(variable);
                return null;
            }

            List<string> tags = [.. document.RootElement.EnumerateArray()
                .Where(tag => tag.ValueKind == JsonValueKind.String)
                .Select(tag => ProviderEnvironment.Trimmed(tag.GetString()))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)];
            return tags.Count == 0 ? null : tags;
        }
        catch (JsonException)
        {
            env.Incomplete(variable);
            return null;
        }
    }
}
