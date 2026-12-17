// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Providers.Environment;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Providers.AzureDevOps;

/// <summary>Reads an Azure Pipelines context (Spec 008 §4) from the agent's variables. Pure: no git, no network.</summary>
internal static class AzureDevOpsContextReader
{
    private const string CollectionUri = "SYSTEM_COLLECTIONURI";
    private const string ServicesHost = "dev.azure.com";
    private const string LegacySuffix = ".visualstudio.com";

    /// <summary>Reads the context.</summary>
    /// <param name="variables">The environment.</param>
    /// <returns>The context, without capabilities, and at most one XPD020.</returns>
    public static ProviderContextRead Read(IEnvironmentVariableProvider variables)
    {
        var env = new ProviderEnvironment(variables);

        // The collection URI is both the web root and the API root.
        Uri? collection = env.Url(CollectionUri);
        string? repositoryProvider = env.Required("BUILD_REPOSITORY_PROVIDER");
        bool onAzureRepos = repositoryProvider is null
            || string.Equals(repositoryProvider, "TfsGit", StringComparison.OrdinalIgnoreCase);
        bool isPullRequest = string.Equals(env.Required("BUILD_REASON"), "PullRequest", StringComparison.Ordinal);
        RunContext run = env.Run(CiProvider.AzureDevOps);

        var context = new ProviderContext
        {
            Provider = CiProvider.AzureDevOps,
            ServerUrl = collection,
            ApiUrl = collection,
            Repository = RepositoryOf(env, collection, onAzureRepos),
            RepositoryOnProvider = onAzureRepos,
            RunProject = env.Required("SYSTEM_TEAMPROJECT"),
            Event = EventOf(env, isPullRequest),
            RunId = run.RunId,
            JobAttempt = env.Required("SYSTEM_JOBATTEMPT") ?? "1",
            JobId = env.Guid("SYSTEM_JOBID"),

            // Undocumented, and close to this job's start rather than the run's: good enough for a
            // fallback. Read when set, else the API fills it (Spec 048 §4).
            RunStartedAt = env.Time("SYSTEM_PIPELINESTARTTIME", required: false),
            CommitSha = env.Sha("BUILD_SOURCEVERSION"),
            Branch = isPullRequest
                ? env.Branch("SYSTEM_PULLREQUEST_SOURCEBRANCH") ?? env.Incomplete("SYSTEM_PULLREQUEST_SOURCEBRANCH")
                : env.Branch("BUILD_SOURCEBRANCH"),
            Job = EnvironmentCapture.ReadJob(CiProvider.AzureDevOps, variables.GetVariable),
            Runner = EnvironmentCapture.ReadRunner(CiProvider.AzureDevOps, variables.GetVariable),
            Tokens = AzureDevOpsAdapter.Secrets(variables).Presence,
        };

        if (isPullRequest)
            context = WithPullRequest(context, env, repositoryProvider);

        return new ProviderContextRead(context, env.Diagnostics(CiProvider.AzureDevOps));
    }

    /// <summary>
    /// The organization or collection a collection URI names, URL-decoded: the first path segment on
    /// <c>dev.azure.com</c>, the subdomain of <c>visualstudio.com</c>, the last path segment on Azure
    /// DevOps Server. <see langword="null"/> for any other shape.
    /// </summary>
    internal static string? OrganizationOf(Uri collection)
    {
        string[] segments = Segments(collection.AbsolutePath);
        if (string.Equals(collection.Host, ServicesHost, StringComparison.OrdinalIgnoreCase))
            return segments.Length == 0 ? null : segments[0];

        if (collection.Host.EndsWith(LegacySuffix, StringComparison.OrdinalIgnoreCase))
        {
            string organization = collection.Host[..^LegacySuffix.Length];
            return organization.Length == 0 || organization.Contains('.', StringComparison.Ordinal) ? null : organization;
        }

        return segments.Length == 0 ? null : segments[^1];
    }

    private static RunEvent EventOf(ProviderEnvironment env, bool isPullRequest)
    {
        if (isPullRequest)
            return RunEvent.PullRequest;

        // Set on every non-PR build; the branch read below relies on this report.
        string? sourceBranch = env.Required("BUILD_SOURCEBRANCH");
        if (sourceBranch is not null && sourceBranch.StartsWith("refs/tags/", StringComparison.Ordinal))
            return RunEvent.Other;

        return env.Text("BUILD_REASON") switch
        {
            "IndividualCI" or "BatchedCI" => RunEvent.Push,
            "Schedule" => RunEvent.Scheduled,
            "Manual" => RunEvent.Manual,
            _ => RunEvent.Other,
        };
    }

    private static string? RepositoryOf(ProviderEnvironment env, Uri? collection, bool onAzureRepos)
    {
        string? name = env.Required("BUILD_REPOSITORY_NAME");
        if (collection is null)
            return null;

        string? organization = OrganizationOf(collection);
        if (organization is null)
        {
            env.Incomplete(CollectionUri);
            return null;
        }

        // A pipeline may build another project's repo: on Azure Repos the repo URI names its project.
        string? project = (onAzureRepos ? ProjectOfRepository(env.Text("BUILD_REPOSITORY_URI"), collection) : null)
            ?? env.Required("SYSTEM_TEAMPROJECT");
        return project is null || name is null ? null : organization + "/" + project + "/" + name;
    }

    // <collection>/<project>/_git/<repo> → project. In the short form <collection>/_git/<repo> the
    // project has the repo's name. Any other shape or another host says nothing about it (Spec 048 §9).
    private static string? ProjectOfRepository(string? repositoryUri, Uri collection)
    {
        if (ProviderEnvironment.HttpUrl(repositoryUri) is not { } uri || uri.Scheme != collection.Scheme)
            return null;

        return PathInCollection(uri, collection) switch
        {
            ["_git", var repository] => repository,
            [var project, "_git", _] => project,
            _ => null,
        };
    }

    // The URI's path below the collection; null when it is not in the collection.
    private static string[]? PathInCollection(Uri uri, Uri collection)
    {
        // Azure DevOps Services: one organization has several addresses.
        if (ServicesPath(collection) is { } home)
        {
            return ServicesPath(uri) is { } path && string.Equals(path.Organization, home.Organization, StringComparison.OrdinalIgnoreCase)
                ? path.Below
                : null;
        }

        string[] segments = Segments(uri.AbsolutePath);
        string[] collectionPath = Segments(collection.AbsolutePath);
        return string.Equals(uri.Host, collection.Host, StringComparison.OrdinalIgnoreCase)
            && segments.Take(collectionPath.Length).SequenceEqual(collectionPath, StringComparer.OrdinalIgnoreCase)
                ? segments[collectionPath.Length..]
                : null;
    }

    // dev.azure.com/<organization>/…, <organization>.visualstudio.com/… or the latter with DefaultCollection.
    private static (string Organization, string[] Below)? ServicesPath(Uri uri)
    {
        bool current = string.Equals(uri.Host, ServicesHost, StringComparison.OrdinalIgnoreCase);
        if (!current && !uri.Host.EndsWith(LegacySuffix, StringComparison.OrdinalIgnoreCase))
            return null;
        if (OrganizationOf(uri) is not { } organization)
            return null;

        string[] segments = Segments(uri.AbsolutePath);
        bool skipFirst = current
            || (segments.Length > 0 && string.Equals(segments[0], "DefaultCollection", StringComparison.OrdinalIgnoreCase));
        return (organization, skipFirst ? segments[1..] : segments);
    }

    private static ProviderContext WithPullRequest(ProviderContext context, ProviderEnvironment env, string? repositoryProvider)
    {
        string? target = env.Branch("SYSTEM_PULLREQUEST_TARGETBRANCH") ?? env.Incomplete("SYSTEM_PULLREQUEST_TARGETBRANCH");

        // Spec 011 resolves the target branch to the merge base: Azure DevOps gives no base SHA.
        context = context with { DiffBase = target is null ? null : new DiffBase(null, target) };

        // On a GitHub repo PULLREQUESTID is GitHub's internal id; the number users see is separate (Spec 048 §9).
        bool onGitHub = string.Equals(repositoryProvider, "GitHub", StringComparison.OrdinalIgnoreCase)
            || string.Equals(repositoryProvider, "GitHubEnterprise", StringComparison.OrdinalIgnoreCase);
        int? number = env.Number(onGitHub ? "SYSTEM_PULLREQUEST_PULLREQUESTNUMBER" : "SYSTEM_PULLREQUEST_PULLREQUESTID");
        if (number is null)
            return context;

        return context with
        {
            PullRequest = new PullRequestRef
            {
                Number = number.Value,
                BaseBranch = target,
                HeadBranch = context.Branch,
                HeadSha = env.Sha("SYSTEM_PULLREQUEST_SOURCECOMMITID", required: false),
                IsFork = ForkOf(env),
            },
        };
    }

    private static bool? ForkOf(ProviderEnvironment env)
    {
        const string variable = "SYSTEM_PULLREQUEST_ISFORK";
        string? value = env.Text(variable);
        if (value is null)
            return null;
        if (bool.TryParse(value, out bool isFork))
            return isFork;

        env.Incomplete(variable);
        return null;
    }

    private static string[] Segments(string path) =>
        [.. path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString)];
}
