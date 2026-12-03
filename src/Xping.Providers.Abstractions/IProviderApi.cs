// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers;

/// <summary>
/// The few context fields only the provider API knows (§6). Calls only
/// <see cref="ProviderContext.ApiUrl"/>, with the provider's own token: the one outbound call Xping
/// makes. Never throws for an HTTP failure; a failure is a lookup with gaps.
/// </summary>
public interface IProviderApi
{
    /// <summary>Whether this provider's lookups are built. <see langword="false"/> for <see cref="NoProviderApi"/>.</summary>
    bool IsSupported { get; }

    /// <summary>Looks up when the run and this job started.</summary>
    /// <param name="ct">Cancels the lookup.</param>
    /// <returns>The lookup.</returns>
    Task<ApiLookup<RunTimes>> GetRunTimesAsync(CancellationToken ct);

    /// <summary>Looks up the repository's default branch.</summary>
    /// <param name="ct">Cancels the lookup.</param>
    /// <returns>The lookup.</returns>
    Task<ApiLookup<string>> GetDefaultBranchAsync(CancellationToken ct);

    /// <summary>Looks up the pull request's title and description.</summary>
    /// <param name="ct">Cancels the lookup.</param>
    /// <returns>The lookup.</returns>
    Task<ApiLookup<PullRequestDetails>> GetPullRequestTextAsync(CancellationToken ct);

    /// <summary>
    /// Finds the pull request of a GitHub <c>workflow_run</c> from a fork, by the triggering run's
    /// head SHA and head repository.
    /// </summary>
    /// <param name="ct">Cancels the lookup.</param>
    /// <returns>The lookup.</returns>
    Task<ApiLookup<PullRequestRef>> GetPullRequestOfRunAsync(CancellationToken ct);
}

/// <summary>What a command asks the provider API for (§6). Each is looked up only while its field is unknown.</summary>
[Flags]
public enum ContextNeeds
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary><see cref="ProviderContext.RunStartedAt"/> and <see cref="ProviderContext.JobStartedAt"/>.</summary>
    JobTimes = 1,

    /// <summary><see cref="ProviderContext.DefaultBranch"/>.</summary>
    DefaultBranch = 2,

    /// <summary>The pull request's title and description.</summary>
    PullRequestText = 4,

    /// <summary>The pull request of a <c>workflow_run</c> whose payload names none.</summary>
    PullRequestOfRun = 8,
}

/// <summary>The outcome of one lookup (Spec 047 §10).</summary>
/// <typeparam name="T">What is looked up.</typeparam>
/// <param name="Value">What was found; may be partly filled.</param>
/// <param name="Status">How it went.</param>
/// <param name="Gaps">One entry per field the lookup covers and left <see langword="null"/>.</param>
public sealed record ApiLookup<T>(T? Value, ApiLookupStatus Status, IReadOnlyList<LookupGap> Gaps);

/// <summary>How a lookup went.</summary>
public enum ApiLookupStatus
{
    /// <summary>Everything was found.</summary>
    Found,

    /// <summary>Some fields were found; the rest are gaps.</summary>
    Partial,

    /// <summary>The provider has no such value.</summary>
    NotFound,

    /// <summary>The call failed.</summary>
    Failed,

    /// <summary>No token, so nothing was called. No diagnostic: the capability says why.</summary>
    NoToken,

    /// <summary>This provider has no such lookup. No diagnostic.</summary>
    NotSupported,
}

/// <summary>A field a lookup left <see langword="null"/>, and why. Never carries a token or a response body.</summary>
/// <param name="Field">The context field, as its property path (<c>JobStartedAt</c>, <c>PullRequest.Title</c>).</param>
/// <param name="HttpStatus">The HTTP status, when a call answered.</param>
/// <param name="Reason">Why, for a person.</param>
/// <param name="Permission">The token permission the lookup needs, when one is missing.</param>
public sealed record LookupGap(string Field, int? HttpStatus, string Reason, string? Permission);

/// <summary>When the run and this job started, in UTC.</summary>
/// <param name="RunStartedAt">The run's start.</param>
/// <param name="JobStartedAt">This job's start.</param>
public sealed record RunTimes(DateTimeOffset? RunStartedAt, DateTimeOffset? JobStartedAt);

/// <summary>A pull request's text. Untrusted. Commit messages are Spec 011's.</summary>
/// <param name="Title">The title.</param>
/// <param name="Description">The description.</param>
public sealed record PullRequestDetails(string? Title, string? Description);
