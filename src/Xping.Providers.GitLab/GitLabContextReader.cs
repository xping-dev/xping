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
            Job = EnvironmentCapture.ReadJob(CiProvider.GitLab, variables.GetVariable),
            Runner = EnvironmentCapture.ReadRunner(CiProvider.GitLab, variables.GetVariable),
            Tokens = GitLabAdapter.Secrets(variables).Presence,
        };

        if (isMergeRequest)
            context = WithMergeRequest(context, env, commitSha);

        CheckTags(env);
        return new ProviderContextRead(context, env.Diagnostics(CiProvider.GitLab));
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

                // Every MR has a title, so a missing one is a broken run (Spec 049 §4.2). The description
                // may be empty, which GitLab sets as an empty variable; it is cut at 2 700 characters and
                // used as is, and the truncation flag isn't read.
                Title = env.Required("CI_MERGE_REQUEST_TITLE"),
                Description = env.Text("CI_MERGE_REQUEST_DESCRIPTION"),
            },
        };
    }

    // EnvironmentCapture reads a malformed CI_RUNNER_TAGS as no tags; the reader also reports it.
    private static void CheckTags(ProviderEnvironment env)
    {
        const string variable = "CI_RUNNER_TAGS";
        string? json = env.Text(variable);
        if (json is null)
            return;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                env.Incomplete(variable);
        }
        catch (JsonException)
        {
            env.Incomplete(variable);
        }
    }
}
