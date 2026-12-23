// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Time.Testing;
using Xping.Providers.Comments;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.AzureDevOps.Tests.Api;

/// <summary>The thread client (Spec 035 §9.2) against recorded responses to a job's <c>System.AccessToken</c> (Spec 048 §8).</summary>
public sealed class RecordedThreadTests : IDisposable
{
    private const string Marker = "<!-- xping:check -->";
    private const string RepositoryId = "00000000-0000-0000-0000-000000000007";
    private const string RecordedRef = $$"""{"repositoryId":"{{RepositoryId}}","threadId":4,"commentId":1}""";

    private static readonly VcsRepositoryRef Repository = new(
        SessionCiProvider.AzureDevOps, new Uri("https://dev.azure.com/xping-fixtures/"), "ContextFixtures", "context-fixtures", RepositoryId);

    private static readonly VcsCredential Credential = new("thebuildtoken");

    private readonly RecordedApi _api = new("azure-devops");
    private readonly HttpClient _http;
    private readonly AzureDevOpsVcsProvider _client;

    public RecordedThreadTests()
    {
        _http = new HttpClient(_api);
        _client = new AzureDevOpsVcsProvider(_http, new FakeTimeProvider());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task TheRepositoryResolvesToItsId()
    {
        _api.Serve("repository");

        VcsCallResult<VcsRepositoryRef> resolved =
            await _client.ResolveRepositoryAsync(Repository with { ExternalRepositoryId = null }, Credential, Ct);

        Assert.Equal(RepositoryId, resolved.Value!.ExternalRepositoryId);
    }

    [Fact]
    public async Task TheBuildTokenFindsItsOwnThread()
    {
        _api.Serve("connection-data").Serve("threads");

        VcsCallResult<VcsComment?> found = await _client.FindOwnCommentAsync(Repository, 2, Marker, Credential, Ct);

        Assert.Equal((RecordedRef, Marker + "\nfirst"), (found.Value!.Ref.Json, found.Value.Body));
    }

    [Fact]
    public async Task ACreatedThreadGivesItsReference()
    {
        _api.Serve("thread-created");

        VcsCallResult<VcsCommentRef> created = await _client.CreateCommentAsync(Repository, 2, Marker + "\nfirst", Credential, Ct);

        Assert.Equal(RecordedRef, created.Value!.Json);
    }

    [Fact]
    public async Task ACommentIsUpdated()
    {
        _api.Serve("comment-updated");

        VcsCallResult updated = await _client.UpdateCommentAsync(Repository, 2, new VcsCommentRef(RecordedRef), Marker + "\nedited", Credential, Ct);

        Assert.True(updated.IsSuccess);
    }

    [Theory]
    [InlineData("threads-forbidden", VcsFailureKind.Forbidden, 403)]
    [InlineData("unauthenticated", VcsFailureKind.Unauthorized, 203)]
    [InlineData("rate-limited", VcsFailureKind.RateLimited, 429)]
    public async Task ARefusedThreadSaysWhy(string recorded, VcsFailureKind kind, int status)
    {
        _api.Serve(recorded, $"POST /xping-fixtures/ContextFixtures/_apis/git/repositories/{RepositoryId}/pullRequests/2/threads?api-version=7.1");

        VcsCallResult<VcsCommentRef> created = await _client.CreateCommentAsync(Repository, 2, "refused", Credential, Ct);

        Assert.Equal((kind, status), (created.Failure!.Kind, created.Failure.HttpStatus!.Value));
    }
}
