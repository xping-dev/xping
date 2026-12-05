// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Comments;
using Xping.Session.Models.Runs;

namespace Xping.Testing.Providers;

/// <summary>
/// A comment client holding at most one Xping comment in memory (Spec 035 §15). Each call can be
/// made to fail by queueing failures for it; a call with nothing queued succeeds.
/// </summary>
internal sealed class FakeVcsProvider(CiProvider provider = CiProvider.GitHub) : IVcsProvider
{
    private int _nextId = 1;

    public CiProvider Provider { get; } = provider;

    /// <summary>Xping's comment on the pull request, if any.</summary>
    public VcsComment? Existing { get; set; }

    /// <summary>Every call, in order: <c>resolve</c>, <c>find</c>, <c>create</c>, <c>update</c>, with the PR number.</summary>
    public List<(string Call, int PullRequest)> Calls { get; } = [];

    /// <summary>Failures the next calls of each kind return, in order.</summary>
    public Dictionary<string, Queue<VcsCallFailure>> Failures { get; } = new(StringComparer.Ordinal);

    /// <summary>Queues a failure for the next call of <paramref name="call"/>.</summary>
    public FakeVcsProvider Fail(string call, VcsCallFailure failure)
    {
        if (!Failures.TryGetValue(call, out Queue<VcsCallFailure>? queue))
            Failures[call] = queue = new Queue<VcsCallFailure>();
        queue.Enqueue(failure);
        return this;
    }

    /// <summary>How many times <paramref name="call"/> was made.</summary>
    public int Count(string call) => Calls.Count(c => c.Call == call);

    public Task<VcsCallResult<VcsRepositoryRef>> ResolveRepositoryAsync(VcsRepositoryRef repo, VcsCredential credential, CancellationToken ct) =>
        Task.FromResult(Next("resolve", 0) is { } failure
            ? VcsCallResult<VcsRepositoryRef>.Fail(failure)
            : VcsCallResult<VcsRepositoryRef>.Success(repo with { ExternalRepositoryId = "42" }));

    public Task<VcsCallResult<VcsCommentRef>> CreateCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, string body, VcsCredential credential, CancellationToken ct)
    {
        if (Next("create", pullRequestNumber) is { } failure)
            return Task.FromResult(VcsCallResult<VcsCommentRef>.Fail(failure));

        Existing = new VcsComment(new VcsCommentRef($"{{\"id\":{_nextId++}}}"), body);
        return Task.FromResult(VcsCallResult<VcsCommentRef>.Success(Existing.Ref));
    }

    public Task<VcsCallResult> UpdateCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, VcsCommentRef comment, string body, VcsCredential credential, CancellationToken ct)
    {
        if (Next("update", pullRequestNumber) is { } failure)
            return Task.FromResult(VcsCallResult.Fail(failure));

        Existing = new VcsComment(comment, body);
        return Task.FromResult(VcsCallResult.Success);
    }

    public Task<VcsCallResult<VcsComment?>> FindOwnCommentAsync(VcsRepositoryRef repo, int pullRequestNumber, string marker, VcsCredential credential, CancellationToken ct) =>
        Task.FromResult(Next("find", pullRequestNumber) is { } failure
            ? VcsCallResult<VcsComment?>.Fail(failure)
            : VcsCallResult<VcsComment?>.Success(Existing is { } existing && existing.Body.StartsWith(marker, StringComparison.Ordinal) ? existing : null));

    private VcsCallFailure? Next(string call, int pullRequest)
    {
        Calls.Add((call, pullRequest));
        return Failures.TryGetValue(call, out Queue<VcsCallFailure>? queue) && queue.TryDequeue(out VcsCallFailure? failure)
            ? failure
            : null;
    }
}
