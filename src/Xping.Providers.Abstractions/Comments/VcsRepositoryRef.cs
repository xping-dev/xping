// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Core/Xping.Application/Core/Services/VcsIntegration/VcsRepositoryRef.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using Xping.Session.Models.Runs;

namespace Xping.Providers.Comments;

/// <summary>
/// A repository on a provider (Spec 035 §10). <see cref="ExternalRepositoryId"/> is the GitLab
/// project id or Azure DevOps repository GUID once resolved; null for GitHub.
/// </summary>
/// <param name="Provider">The provider.</param>
/// <param name="ApiUrl">
/// The API root, used as is: <c>GITHUB_API_URL</c>, <c>CI_API_V4_URL</c>, <c>SYSTEM_COLLECTIONURI</c>.
/// The only host a client calls.
/// </param>
/// <param name="Owner">GitHub: the owner. GitLab: the namespace path. Azure DevOps: the project.</param>
/// <param name="Name">The repository's name.</param>
/// <param name="ExternalRepositoryId">The id the provider addresses the repository by, once resolved.</param>
public sealed record VcsRepositoryRef(CiProvider Provider, Uri ApiUrl, string Owner, string Name, string? ExternalRepositoryId)
{
    /// <summary>
    /// <paramref name="relative"/> under <see cref="ApiUrl"/>: a trailing <c>/</c> trimmed and one
    /// added, so <c>https://ghes/api/v3</c> keeps <c>v3</c> and a collection URI ending in <c>/</c> doesn't double it.
    /// </summary>
    /// <param name="relative">The path and query, with each value already escaped.</param>
    /// <returns>The address.</returns>
    public Uri Address(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        return new Uri(ApiUrl.AbsoluteUri.TrimEnd('/') + "/" + relative.TrimStart('/'));
    }

    /// <summary>
    /// The repository of a context: <see cref="ProviderContext.ApiUrl"/> and
    /// <see cref="ProviderContext.Repository"/> split the provider's way. GitHub <c>owner/name</c>;
    /// GitLab <c>group/sub/project</c>, owner <c>group/sub</c>; Azure DevOps <c>org/project/repo</c>,
    /// owner the project (the organization is already in the API URL).
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>The repository; <see langword="null"/> when the API URL is unknown or the name has the wrong shape.</returns>
    public static VcsRepositoryRef? For(ProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.ApiUrl is not { } apiUrl || context.Repository is not { Length: > 0 } repository)
            return null;

        string[] parts = repository.Split('/');
        if (parts.Any(part => part.Length == 0))
            return null;

        return context.Provider switch
        {
            CiProvider.GitHub when parts.Length == 2 => new(context.Provider, apiUrl, parts[0], parts[1], null),
            CiProvider.GitLab when parts.Length >= 2 =>
                new(context.Provider, apiUrl, string.Join('/', parts[..^1]), parts[^1], null),
            CiProvider.AzureDevOps when parts.Length == 3 => new(context.Provider, apiUrl, parts[1], parts[2], null),
            _ => null,
        };
    }
}
