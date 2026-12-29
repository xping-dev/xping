// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Time.Testing;
using Xping.Providers.Comments;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.Abstractions.Tests.Comments;

/// <summary>The upsert rules and the one retry (Spec 035 §9.1, §9.3), against a fake client and clock.</summary>
public sealed class CommentPublisherTests
{
    private const string Report = CommentPublisher.Marker + "\n### ❌ Xping: blocked\n";
    private const string Clean = CommentPublisher.Marker + "\n### ✅ Xping: no findings\n";

    private static readonly VcsRepositoryRef Repository =
        new(SessionCiProvider.GitHub, new Uri("https://api.github.com"), "acme", "widgets", null);

    private readonly FakeTimeProvider _time = new();
    private readonly FakeVcsProvider _client = new();

    [Fact]
    public async Task AReportIsCreatedWhenThereIsNone()
    {
        CommentPublishResult result = await PublishAsync(Report, CommentWrite.CreateOrUpdate);

        Assert.Equal(CommentPublishOutcome.Created, result.Outcome);
        Assert.Equal(Report, _client.Existing!.Body);
        Assert.Equal(["resolve", "find", "create"], _client.Calls.Select(c => c.Call));
    }

    [Fact]
    public async Task AReRunUpdatesTheSameComment()
    {
        await PublishAsync(Report, CommentWrite.CreateOrUpdate);
        VcsCommentRef first = _client.Existing!.Ref;

        CommentPublishResult result = await PublishAsync(Report + "more\n", CommentWrite.CreateOrUpdate);

        Assert.Equal(CommentPublishOutcome.Updated, result.Outcome);
        Assert.Equal(first, _client.Existing!.Ref);
        Assert.Equal(1, _client.Count("create"));
    }

    [Fact]
    public async Task TheSameBodyIsNotWrittenAgain()
    {
        await PublishAsync(Report, CommentWrite.CreateOrUpdate);

        CommentPublishResult result = await PublishAsync(Report, CommentWrite.CreateOrUpdate);

        Assert.Equal(CommentPublishOutcome.Unchanged, result.Outcome);
        Assert.Equal(0, _client.Count("update"));
    }

    [Fact]
    public async Task ABodyStoredWithoutItsTrailingNewlineIsUnchanged()
    {
        await PublishAsync(Report, CommentWrite.CreateOrUpdate);
        _client.Existing = _client.Existing! with { Body = Report.TrimEnd('\n') };

        CommentPublishResult result = await PublishAsync(Report, CommentWrite.CreateOrUpdate);

        Assert.Equal(CommentPublishOutcome.Unchanged, result.Outcome);
        Assert.Equal(0, _client.Count("update"));
    }

    [Fact]
    public async Task ACleanRunUpdatesButNeverCreates()
    {
        CommentPublishResult none = await PublishAsync(Clean, CommentWrite.UpdateOnly);
        Assert.Equal(CommentPublishOutcome.NotNeeded, none.Outcome);
        Assert.Equal(0, _client.Count("create"));

        await PublishAsync(Report, CommentWrite.CreateOrUpdate);
        CommentPublishResult updated = await PublishAsync(Clean, CommentWrite.UpdateOnly);

        Assert.Equal(CommentPublishOutcome.Updated, updated.Outcome);
        Assert.Equal(Clean, _client.Existing!.Body);
    }

    [Fact]
    public async Task AnErrorRunUpdatesButNeverCreates()
    {
        const string error = CommentPublisher.Marker + "\n### ❌ Xping: check failed\n";

        CommentPublishResult none = await PublishAsync(error, CommentWrite.UpdateOnly);
        await PublishAsync(Report, CommentWrite.CreateOrUpdate);
        CommentPublishResult updated = await PublishAsync(error, CommentWrite.UpdateOnly);

        Assert.Equal(CommentPublishOutcome.NotNeeded, none.Outcome);
        Assert.Equal(CommentPublishOutcome.Updated, updated.Outcome);
        Assert.Equal(1, _client.Count("create"));
    }

    [Theory]
    [InlineData(VcsFailureKind.RateLimited, null, 1)]
    [InlineData(VcsFailureKind.RateLimited, 7, 7)]
    [InlineData(VcsFailureKind.Transient, null, 1)]
    public async Task OneRetryOnRateLimitOrTransient(VcsFailureKind kind, int? retryAfterSeconds, int waitSeconds)
    {
        TimeSpan? retryAfter = retryAfterSeconds is { } s ? TimeSpan.FromSeconds(s) : null;
        _client.Fail("find", Failure(kind, retryAfter));

        Task<CommentPublishResult> publishing = PublishAsync(Report, CommentWrite.CreateOrUpdate);
        _time.Advance(TimeSpan.FromSeconds(waitSeconds) - TimeSpan.FromMilliseconds(1));
        Assert.False(publishing.IsCompleted);
        _time.Advance(TimeSpan.FromMilliseconds(1));
        CommentPublishResult result = await publishing;

        Assert.Equal(CommentPublishOutcome.Created, result.Outcome);
        Assert.Equal(2, _client.Count("find"));
    }

    [Fact]
    public async Task OnlyOneRetry()
    {
        _client.Fail("find", Failure(VcsFailureKind.Transient)).Fail("find", Failure(VcsFailureKind.Transient));

        Task<CommentPublishResult> publishing = PublishAsync(Report, CommentWrite.CreateOrUpdate);
        _time.Advance(TimeSpan.FromSeconds(1));
        CommentPublishResult result = await publishing;

        Assert.Equal(CommentPublishOutcome.Failed, result.Outcome);
        Assert.Equal(VcsFailureKind.Transient, result.Failure!.Kind);
        Assert.Equal(2, _client.Count("find"));
    }

    [Fact]
    public async Task ACreateIsNotRetriedOnTransient()
    {
        _client.Fail("create", Failure(VcsFailureKind.Transient));

        CommentPublishResult result = await PublishAsync(Report, CommentWrite.CreateOrUpdate);

        Assert.Equal(CommentPublishOutcome.Failed, result.Outcome);
        Assert.Equal(1, _client.Count("create"));
    }

    [Fact]
    public async Task ARateLimitedCreateIsRetried()
    {
        _client.Fail("create", Failure(VcsFailureKind.RateLimited));

        Task<CommentPublishResult> publishing = PublishAsync(Report, CommentWrite.CreateOrUpdate);
        _time.Advance(TimeSpan.FromSeconds(1));
        CommentPublishResult result = await publishing;

        Assert.Equal(CommentPublishOutcome.Created, result.Outcome);
        Assert.Equal(2, _client.Count("create"));
    }

    [Theory]
    [InlineData(VcsFailureKind.Unauthorized)]
    [InlineData(VcsFailureKind.Forbidden)]
    [InlineData(VcsFailureKind.NotFound)]
    [InlineData(VcsFailureKind.InvalidBody)]
    [InlineData(VcsFailureKind.Unexpected)]
    public async Task NoRetryOnUnauthorized(VcsFailureKind kind)
    {
        await PublishAsync(Report, CommentWrite.CreateOrUpdate);
        _client.Fail("update", Failure(kind));

        CommentPublishResult result = await PublishAsync(Clean, CommentWrite.UpdateOnly);

        Assert.Equal(CommentPublishOutcome.Failed, result.Outcome);
        Assert.Equal(kind, result.Failure!.Kind);
        Assert.Equal(1, _client.Count("update"));
    }

    [Fact]
    public async Task ALongRetryAfterFailsWithoutARetry()
    {
        _client.Fail("resolve", Failure(VcsFailureKind.RateLimited, TimeSpan.FromSeconds(11)));

        CommentPublishResult result = await PublishAsync(Report, CommentWrite.CreateOrUpdate);

        Assert.Equal(CommentPublishOutcome.Failed, result.Outcome);
        Assert.Equal(VcsFailureKind.RateLimited, result.Failure!.Kind);
        Assert.Equal(1, _client.Count("resolve"));
        Assert.Equal(0, _client.Count("find"));
    }

    [Fact]
    public async Task CancellationPropagatesThroughTheWait()
    {
        using var cancellation = new CancellationTokenSource();
        _client.Fail("find", Failure(VcsFailureKind.Transient));

        Task<CommentPublishResult> publishing = new CommentPublisher(_time).PublishAsync(
            new CommentTarget(_client, Repository, 7, new VcsCredential("t")), Report, CommentWrite.CreateOrUpdate, cancellation.Token);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publishing);
    }

    private Task<CommentPublishResult> PublishAsync(string body, CommentWrite write) =>
        new CommentPublisher(_time).PublishAsync(
            new CommentTarget(_client, Repository, 7, new VcsCredential("t")), body, write, TestContext.Current.CancellationToken);

    private static VcsCallFailure Failure(VcsFailureKind kind, TimeSpan? retryAfter = null) =>
        new(kind, "Calling returned HTTP 500", 500, retryAfter);
}
