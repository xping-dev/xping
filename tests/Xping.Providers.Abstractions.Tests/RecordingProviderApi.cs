// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Abstractions.Tests;

/// <summary>A supported API whose answers a test sets, recording which lookups ran.</summary>
internal sealed class RecordingProviderApi : IProviderApi
{
    public List<string> Calls { get; } = [];

    public bool IsSupported => true;

    public ApiLookup<RunTimes> RunTimes { get; init; } = NotFound<RunTimes>();

    public ApiLookup<string> DefaultBranch { get; init; } = NotFound<string>();

    public ApiLookup<PullRequestDetails> PullRequestText { get; init; } = NotFound<PullRequestDetails>();

    public ApiLookup<PullRequestRef> PullRequestOfRun { get; init; } = NotFound<PullRequestRef>();

    public static ApiLookup<T> Found<T>(T value) => new(value, ApiLookupStatus.Found, []);

    public static ApiLookup<T> NotFound<T>() => new(default, ApiLookupStatus.NotFound, []);

    public Task<ApiLookup<RunTimes>> GetRunTimesAsync(CancellationToken ct) => Record(nameof(GetRunTimesAsync), RunTimes);

    public Task<ApiLookup<string>> GetDefaultBranchAsync(CancellationToken ct) => Record(nameof(GetDefaultBranchAsync), DefaultBranch);

    public Task<ApiLookup<PullRequestDetails>> GetPullRequestTextAsync(CancellationToken ct) => Record(nameof(GetPullRequestTextAsync), PullRequestText);

    public Task<ApiLookup<PullRequestRef>> GetPullRequestOfRunAsync(CancellationToken ct) => Record(nameof(GetPullRequestOfRunAsync), PullRequestOfRun);

    private Task<ApiLookup<T>> Record<T>(string call, ApiLookup<T> answer)
    {
        Calls.Add(call);
        return Task.FromResult(answer);
    }
}
