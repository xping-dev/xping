// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Time.Testing;
using Xping.Providers.Comments;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitHub.Tests.Api;

/// <summary>The comment client (Spec 035 §9.2) against recorded responses to a job's <c>GITHUB_TOKEN</c> (Spec 047 §8).</summary>
public sealed class RecordedCommentTests : IDisposable
{
    private const string Marker = "<!-- xping:check -->";
    private const string Comments = "GET /repos/xping-fixtures/context-fixtures/issues/1/comments?per_page=100&page=";

    private static readonly VcsRepositoryRef Repository = new(
        SessionCiProvider.GitHub, new Uri("https://api.github.com"), "xping-fixtures", "context-fixtures", null);

    private static readonly VcsCredential Credential = new("ghs_thejobstoken");

    private readonly RecordedApi _api = new("github");
    private readonly HttpClient _http;
    private readonly GitHubVcsProvider _client;

    public RecordedCommentTests()
    {
        _http = new HttpClient(_api);
        _client = new GitHubVcsProvider(_http, new FakeTimeProvider());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // What GitHub gave the comment record-api.yml created.
    private static string RecordedRef =>
        $$"""{"commentId":{{RecordedApi.Body("github", "comment-created")["id"]!.GetValue<long>()}}}""";

    public void Dispose()
    {
        _http.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task TheJobTokenFindsItsOwnComment()
    {
        // GET /user is 403 for a job token, so a bot's comment with the marker is its own. It is on the
        // first of two pages: the last page is read first.
        _api.Serve("user-forbidden").Serve("issue-comments-page-1", Comments + "1").Serve("issue-comments-page-2", Comments + "2");

        VcsCallResult<VcsComment?> found = await _client.FindOwnCommentAsync(Repository, 1, Marker, Credential, Ct);

        Assert.Equal(RecordedRef, found.Value!.Ref.Json);
        Assert.Equal(Marker + "\nfirst", found.Value.Body);
        Assert.Equal(3, _api.Requests.Count);
    }

    [Fact]
    public async Task ACreatedCommentGivesItsReference()
    {
        _api.Serve("comment-created");

        VcsCallResult<VcsCommentRef> created = await _client.CreateCommentAsync(Repository, 1, Marker + "\nfirst", Credential, Ct);

        Assert.Equal(RecordedRef, created.Value!.Json);
    }

    [Fact]
    public async Task ACommentIsUpdated()
    {
        _api.Serve("comment-updated");

        VcsCallResult updated = await _client.UpdateCommentAsync(Repository, 1, new VcsCommentRef(RecordedRef), Marker + "\nedited", Credential, Ct);

        Assert.True(updated.IsSuccess);
    }

    [Theory]
    [InlineData("comment-forbidden", VcsFailureKind.Forbidden)]
    [InlineData("rate-limited", VcsFailureKind.RateLimited)]
    public async Task ARefusedCommentSaysWhy(string recorded, VcsFailureKind kind)
    {
        _api.Serve(recorded, "POST /repos/xping-fixtures/context-fixtures/issues/1/comments");

        VcsCallResult<VcsCommentRef> created = await _client.CreateCommentAsync(Repository, 1, "refused", Credential, Ct);

        Assert.Equal((kind, 403), (created.Failure!.Kind, created.Failure.HttpStatus!.Value));
    }
}
