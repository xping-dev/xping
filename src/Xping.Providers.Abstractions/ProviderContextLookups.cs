// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Diagnostics;

namespace Xping.Providers;

/// <summary>
/// Fills what only the provider API knows (§6), for the fields a command asks for and still lacks.
/// Separate from reading the context, which stays pure.
/// </summary>
public static class ProviderContextLookups
{
    private const string RunStartedAt = nameof(ProviderContext.RunStartedAt);
    private const string JobStartedAt = nameof(ProviderContext.JobStartedAt);
    private const string DefaultBranch = nameof(ProviderContext.DefaultBranch);
    private const string PullRequest = nameof(ProviderContext.PullRequest);
    private const string PullRequestTitle = PullRequest + "." + nameof(PullRequestRef.Title);
    private const string PullRequestDescription = PullRequest + "." + nameof(PullRequestRef.Description);

    /// <summary>
    /// Looks up each needed field that is still <see langword="null"/>, then derives the capabilities
    /// again from the completed context.
    /// </summary>
    /// <param name="context">The context as read.</param>
    /// <param name="needs">What the command uses.</param>
    /// <param name="api">The adapter's API for this context.</param>
    /// <param name="ct">Cancels the lookups.</param>
    /// <returns>The completed context, and one XPD021 per field a lookup left unknown.</returns>
    public static async Task<(ProviderContext Context, IReadOnlyList<Diagnostic> Diagnostics)> CompleteAsync(
        ProviderContext context, ContextNeeds needs, IProviderApi api, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(api);

        List<Diagnostic> diagnostics = [];

        if (needs.HasFlag(ContextNeeds.JobTimes) && (context.RunStartedAt is null || context.JobStartedAt is null))
        {
            List<string> missing = [];
            if (context.RunStartedAt is null)
                missing.Add(RunStartedAt);
            if (context.JobStartedAt is null)
                missing.Add(JobStartedAt);

            ApiLookup<RunTimes> lookup = await api.GetRunTimesAsync(ct).ConfigureAwait(false);
            if (lookup.Value is { } times)
            {
                context = context with
                {
                    RunStartedAt = context.RunStartedAt ?? times.RunStartedAt?.ToUniversalTime(),
                    JobStartedAt = context.JobStartedAt ?? times.JobStartedAt?.ToUniversalTime(),
                };
            }

            Report(lookup, [.. missing], diagnostics);
        }

        if (needs.HasFlag(ContextNeeds.DefaultBranch) && context.DefaultBranch is null)
        {
            ApiLookup<string> lookup = await api.GetDefaultBranchAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(lookup.Value))
                context = context with { DefaultBranch = lookup.Value };

            Report(lookup, [DefaultBranch], diagnostics);
        }

        // Before the PR text, so a PR found here can have its text looked up too.
        if (needs.HasFlag(ContextNeeds.PullRequestOfRun)
            && context.PullRequest is null
            && context.TriggeringRun is { IsPullRequest: true, HeadSha: not null, HeadRepository: not null } run)
        {
            ApiLookup<PullRequestRef> lookup = await api.GetPullRequestOfRunAsync(ct).ConfigureAwait(false);

            // The head and fork flag come from the trusted payload, never from the response.
            if (lookup.Value is { } found)
                context = context with { PullRequest = found with { HeadSha = run.HeadSha, IsFork = run.IsFork } };

            Report(lookup, [PullRequest], diagnostics);
        }

        // A title is required on every provider: a null description next to one is empty, not unread.
        if (needs.HasFlag(ContextNeeds.PullRequestText) && context.PullRequest is { Title: null } pullRequest)
        {
            ApiLookup<PullRequestDetails> lookup = await api.GetPullRequestTextAsync(ct).ConfigureAwait(false);
            if (lookup.Value is { } details)
            {
                context = context with
                {
                    PullRequest = pullRequest with
                    {
                        Title = details.Title,
                        Description = pullRequest.Description ?? details.Description,
                    },
                };
            }

            string[] missing = pullRequest.Description is null
                ? [PullRequestTitle, PullRequestDescription]
                : [PullRequestTitle];
            Report(lookup, missing, diagnostics);
        }

        context = context with { Capabilities = ProviderCapabilities.From(context, api) };
        return (context, diagnostics);
    }

    // One XPD021 per gap in a field this command still lacked. A failure that names no field is
    // still reported once, so it is never silent.
    private static void Report<T>(ApiLookup<T> lookup, string[] fields, List<Diagnostic> diagnostics)
    {
        if (lookup.Status is ApiLookupStatus.NoToken or ApiLookupStatus.NotSupported)
            return;

        IReadOnlyList<LookupGap> gaps = lookup.Gaps ?? [];
        List<LookupGap> reported = [.. gaps.Where(g => fields.Contains(g.Field, StringComparer.Ordinal))];

        if (reported.Count == 0 && lookup.Status == ApiLookupStatus.Failed)
            reported.Add(new LookupGap(fields[0], null, "the lookup failed", null));

        foreach (LookupGap gap in reported)
            diagnostics.Add(DiagnosticCodes.Create(DiagnosticCodes.ProviderLookupFailed, Message(gap)));
    }

    private static string Message(LookupGap gap)
    {
        string status = gap.HttpStatus is { } code
            ? string.Create(CultureInfo.InvariantCulture, $" (HTTP {code})")
            : string.Empty;
        string permission = gap.Permission is null ? string.Empty : $"; it needs the {gap.Permission} permission";

        return $"The provider API lookup of {gap.Field} failed{status}: {gap.Reason}{permission}.";
    }
}
