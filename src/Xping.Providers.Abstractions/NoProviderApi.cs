// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers;

/// <summary>
/// The API of a provider whose lookups aren't built: every lookup is "not supported", with no call
/// and no diagnostic (§6). GitLab's for good, since everything Xping reads there is in env.
/// </summary>
public sealed class NoProviderApi : IProviderApi
{
    private NoProviderApi()
    {
    }

    /// <summary>The one instance.</summary>
    public static NoProviderApi Instance { get; } = new();

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public Task<ApiLookup<RunTimes>> GetRunTimesAsync(CancellationToken ct) => NotSupported<RunTimes>();

    /// <inheritdoc />
    public Task<ApiLookup<string>> GetDefaultBranchAsync(CancellationToken ct) => NotSupported<string>();

    /// <inheritdoc />
    public Task<ApiLookup<PullRequestDetails>> GetPullRequestTextAsync(CancellationToken ct) => NotSupported<PullRequestDetails>();

    /// <inheritdoc />
    public Task<ApiLookup<PullRequestRef>> GetPullRequestOfRunAsync(CancellationToken ct) => NotSupported<PullRequestRef>();

    private static Task<ApiLookup<T>> NotSupported<T>() =>
        Task.FromResult(new ApiLookup<T>(default, ApiLookupStatus.NotSupported, []));
}
