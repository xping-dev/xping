// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e tests/Xping.Providers.Tests/VcsIntegration/AzureDevOpsVcsProviderContractTests.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using Xping.Providers.Comments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.AzureDevOps.Tests;

/// <summary>
/// The Azure DevOps comment client against recorded Azure DevOps responses (Spec 035 §9.2, §10). The
/// API URL is the collection URI; the owner is the project. The repository is resolved (its GUID)
/// unless a test is about resolution.
/// </summary>
public sealed class AzureDevOpsVcsProviderContractTests : IDisposable
{
    private const string Pat = "ado-personal-access-token";
    private const string Jwt = "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ4In0.c2lnbmF0dXJl";
    private const string RepositoryId = "5febef5a-833d-4e14-b9c0-14cb638f91e6";
    private const string SelfId = "8a1b2c3d-0000-4000-8000-000000000001";
    private const string ThreadsPath = "/fabrikam/Shop/_apis/git/repositories/" + RepositoryId + "/pullRequests/7/threads";
    private const string Marker = "<!-- xping:check -->";

    private static readonly string BasicAuth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + Pat));

    private readonly FakeHttpHandler _handler = new();
    private readonly HttpClient _http;
    private readonly AzureDevOpsCommentOptions _options = new();
    private readonly AzureDevOpsVcsProvider _sut;
    private readonly VcsRepositoryRef _repo = new(CiProvider.AzureDevOps, new Uri("https://dev.azure.com/fabrikam/"), "Shop", "web", RepositoryId);
    private readonly VcsCredential _credential = new(Pat);

    public AzureDevOpsVcsProviderContractTests()
    {
        _http = new HttpClient(_handler);
        _sut = new AzureDevOpsVcsProvider(_http, new FakeTimeProvider(), _options);
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
    }

    [Fact]
    public async Task ServicesResolvesToTheRepositoryGuid()
    {
        _handler.On(HttpMethod.Get, "/fabrikam/Shop/_apis/git/repositories/web",
            _ => FakeHttpHandler.Respond(200, $$"""{"id":"{{RepositoryId}}","name":"web"}"""), query: "api-version=7.1");

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(_repo with { ExternalRepositoryId = null }, _credential, TestContext.Current.CancellationToken);

        result.Value!.ExternalRepositoryId.Should().Be(RepositoryId);
        RecordedRequest sent = _handler.Requests.Single();
        sent.Authorization.Should().Be(BasicAuth);
        sent.UserAgent.Should().StartWith("xping/");
    }

    [Fact]
    public async Task AJwtIsSentAsBearer()
    {
        _handler.On(HttpMethod.Get, "/fabrikam/Shop/_apis/git/repositories/web", _ => FakeHttpHandler.Respond(200, $$"""{"id":"{{RepositoryId}}"}"""));

        await _sut.ResolveRepositoryAsync(_repo with { ExternalRepositoryId = null }, new VcsCredential(Jwt), TestContext.Current.CancellationToken);

        _handler.Requests.Single().Authorization.Should().Be("Bearer " + Jwt);
    }

    [Fact]
    public async Task AServerWithACollectionAndSpacesEscapesEachSegment()
    {
        VcsRepositoryRef server = new(CiProvider.AzureDevOps, new Uri("https://tfs.example/tfs/Default%20Collection/"), "Online Shop", "My Repo", null);
        _handler.On(HttpMethod.Get, "/tfs/Default%20Collection/Online%20Shop/_apis/git/repositories/My%20Repo",
            _ => FakeHttpHandler.Respond(200, $$"""{"id":"{{RepositoryId}}"}"""));

        VcsCallResult<VcsRepositoryRef> result = await _sut.ResolveRepositoryAsync(server, _credential, TestContext.Current.CancellationToken);

        result.Value!.ExternalRepositoryId.Should().Be(RepositoryId);
        _handler.Requests.Single().Uri.Query.Should().Be("?api-version=7.1");
    }

    [Fact]
    public async Task ARepositoryThatIsNotVisibleIsNotFound()
    {
        _handler.On(HttpMethod.Get, "/fabrikam/Shop/_apis/git/repositories/web", _ => FakeHttpHandler.Respond(404, """{"message":"TF401019"}"""));

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(_repo with { ExternalRepositoryId = null }, _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.NotFound);
    }

    [Theory]
    [InlineData(203)]
    [InlineData(200)]
    public async Task ASignInPageIsUnauthorized(int status)
    {
        _handler.On(HttpMethod.Get, "/fabrikam/Shop/_apis/git/repositories/web",
            _ => FakeHttpHandler.Respond(status, "<html><body>Sign in</body></html>", ("Content-Type", "text/html; charset=utf-8")));

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(_repo with { ExternalRepositoryId = null }, _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unauthorized);
    }

    [Theory]
    [InlineData("""{"name":"web"}""")]
    [InlineData("""{"id":42}""")]
    [InlineData("not json")]
    public async Task AResponseWithoutARepositoryIdIsUnexpected(string body)
    {
        _handler.On(HttpMethod.Get, "/fabrikam/Shop/_apis/git/repositories/web", _ => FakeHttpHandler.Respond(200, body));

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(_repo with { ExternalRepositoryId = null }, _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
    }

    [Fact]
    public async Task ACreatedCommentOpensAClosedThreadAndReturnsItsReference()
    {
        _handler.On(HttpMethod.Post, ThreadsPath,
            _ => FakeHttpHandler.Respond(200, """{"id":148,"status":"closed","comments":[{"id":1,"content":"hello"}]}"""), query: "api-version=7.1");

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Value!.Json.Should().Be($$"""{"repositoryId":"{{RepositoryId}}","threadId":148,"commentId":1}""");
        JsonElement sent = JsonDocument.Parse(_handler.Requests.Single().Body!).RootElement;
        sent.GetProperty("status").GetString().Should().Be("closed");
        JsonElement comment = sent.GetProperty("comments")[0];
        comment.GetProperty("parentCommentId").GetInt32().Should().Be(0);
        comment.GetProperty("content").GetString().Should().Be("hello");
        comment.GetProperty("commentType").GetString().Should().Be("text");
    }

    [Fact]
    public async Task TheConfiguredThreadStatusIsSent()
    {
        _options.ThreadStatus = "active";
        _handler.On(HttpMethod.Post, ThreadsPath, _ => FakeHttpHandler.Respond(200, """{"id":148,"comments":[{"id":1}]}"""));

        await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        JsonDocument.Parse(_handler.Requests.Single().Body!).RootElement.GetProperty("status").GetString().Should().Be("active");
    }

    [Fact]
    public async Task CreatingOnAnUnresolvedRepositoryIsUnexpectedWithoutACall()
    {
        VcsCallResult<VcsCommentRef> result =
            await _sut.CreateCommentAsync(_repo with { ExternalRepositoryId = null }, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task AnUpdateUsesTheRepositoryOfTheReference()
    {
        const string other = "0a6c5d3e-1111-2222-3333-444455556666";
        _handler.On(HttpMethod.Patch, $"/fabrikam/Shop/_apis/git/repositories/{other}/pullRequests/7/threads/148/comments/1",
            _ => FakeHttpHandler.Respond(200));

        VcsCallResult result = await _sut.UpdateCommentAsync(_repo, 7, Ref(148, 1, other), "edited", _credential, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task UpdatingACommentAUserDeletedIsNotFound()
    {
        // Azure DevOps accepts the edit of a deleted comment and keeps it hidden.
        _handler.On(HttpMethod.Patch, ThreadsPath + "/148/comments/1",
            _ => FakeHttpHandler.Respond(200, """{"id":1,"content":"edited","isDeleted":true}"""));

        VcsCallResult result = await _sut.UpdateCommentAsync(_repo, 7, Ref(148, 1), "edited", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.NotFound);
    }

    [Fact]
    public async Task UpdatingWithAGitLabReferenceIsUnexpectedWithoutACall()
    {
        VcsCallResult result = await _sut.UpdateCommentAsync(
            _repo, 7, new VcsCommentRef("""{"projectId":42,"noteId":987}"""), "edited", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task AReRunUpdatesTheSameComment()
    {
        GivenSelf();
        _handler.On(HttpMethod.Post, ThreadsPath, _ => FakeHttpHandler.Respond(200, """{"id":148,"comments":[{"id":1}]}"""));
        VcsCallResult<VcsCommentRef> created = await _sut.CreateCommentAsync(_repo, 7, Marker + "\nfirst", _credential, TestContext.Current.CancellationToken);

        _handler.On(HttpMethod.Get, ThreadsPath, _ => FakeHttpHandler.Respond(200, Threads((148, Marker + "\nfirst", SelfId, false, false))));
        _handler.On(HttpMethod.Patch, ThreadsPath + "/148/comments/1", _ => FakeHttpHandler.Respond(200, """{"id":1}"""));
        VcsCallResult<VcsComment?> found = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);
        VcsCallResult updated = await _sut.UpdateCommentAsync(_repo, 7, found.Value!.Ref, Marker + "\nsecond", _credential, TestContext.Current.CancellationToken);

        found.Value.Ref.Should().Be(created.Value);
        updated.IsSuccess.Should().BeTrue();
        JsonDocument.Parse(_handler.Requests[^1].Body!).RootElement.GetProperty("content").GetString().Should().Be(Marker + "\nsecond");
    }

    [Fact]
    public async Task TheNewestOwnCommentIsFound()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, ThreadsPath, _ => FakeHttpHandler.Respond(200, Threads(
            (140, Marker + " older", SelfId, false, false),
            (148, Marker + " newest", SelfId, false, false),
            (150, "LGTM", "someone", false, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Ref.Json.Should().Be($$"""{"repositoryId":"{{RepositoryId}}","threadId":148,"commentId":1}""");
    }

    [Fact]
    public async Task OnlyOwnCommentsAreFound()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, ThreadsPath, _ => FakeHttpHandler.Respond(200, Threads(
            (140, Marker + " mine", SelfId.ToUpperInvariant(), false, false),
            (148, Marker + " forged", "11111111-0000-4000-8000-000000000002", false, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Ref.Json.Should().Be($$"""{"repositoryId":"{{RepositoryId}}","threadId":140,"commentId":1}""");
    }

    [Fact]
    public async Task DeletedThreadsAndCommentsAreSkipped()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, ThreadsPath, _ => FakeHttpHandler.Respond(200, Threads(
            (140, Marker, SelfId, false, true),
            (141, Marker, SelfId, true, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task TheMarkerMustStartTheBody()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, ThreadsPath, _ => FakeHttpHandler.Respond(200, Threads((140, "report\n" + Marker, SelfId, false, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task FindReturnsTheBody()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, ThreadsPath, _ => FakeHttpHandler.Respond(200, Threads((140, Marker + "\nbody", SelfId, false, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Body.Should().Be(Marker + "\nbody");
    }

    [Theory]
    [InlineData("https://dev.azure.com/fabrikam/")]
    [InlineData("https://dev.azure.com/fabrikam")]
    [InlineData("https://tfs.example/tfs/DefaultCollection/")]
    public async Task EveryCallGoesToTheApiUrl(string apiRoot)
    {
        ArgumentNullException.ThrowIfNull(apiRoot);
        VcsRepositoryRef repo = _repo with { ApiUrl = new Uri(apiRoot), ExternalRepositoryId = null };
        string root = apiRoot.TrimEnd('/');
        string prefix = new Uri(root).AbsolutePath;
        string threads = $"{prefix}/Shop/_apis/git/repositories/{RepositoryId}/pullRequests/7/threads";
        _handler.On(HttpMethod.Get, prefix + "/Shop/_apis/git/repositories/web", _ => FakeHttpHandler.Respond(200, $$"""{"id":"{{RepositoryId}}"}"""));
        _handler.On(HttpMethod.Get, prefix + "/_apis/connectionData", _ => FakeHttpHandler.Respond(200, $$$"""{"authenticatedUser":{"id":"{{{SelfId}}}"}}"""));
        _handler.On(HttpMethod.Get, threads, _ => FakeHttpHandler.Respond(200, """{"value":[]}"""));
        _handler.On(HttpMethod.Post, threads, _ => FakeHttpHandler.Respond(200, """{"id":148,"comments":[{"id":1}]}"""));
        _handler.On(HttpMethod.Patch, threads + "/148/comments/1", _ => FakeHttpHandler.Respond(200));

        VcsRepositoryRef resolved = (await _sut.ResolveRepositoryAsync(repo, _credential, TestContext.Current.CancellationToken)).Value!;
        await _sut.FindOwnCommentAsync(resolved, 7, Marker, _credential, TestContext.Current.CancellationToken);
        VcsCallResult<VcsCommentRef> created = await _sut.CreateCommentAsync(resolved, 7, "x", _credential, TestContext.Current.CancellationToken);
        await _sut.UpdateCommentAsync(resolved, 7, created.Value!, "y", _credential, TestContext.Current.CancellationToken);

        _handler.Requests.Should().HaveCount(5);
        _handler.Requests.Should().AllSatisfy(r =>
        {
            r.Uri.AbsoluteUri.Should().StartWith(root + "/");
            r.Uri.AbsolutePath.Should().NotContain("//");
        });
    }

    [Theory]
    [InlineData(401, VcsFailureKind.Unauthorized)]
    [InlineData(403, VcsFailureKind.Forbidden)]
    [InlineData(404, VcsFailureKind.NotFound)]
    [InlineData(400, VcsFailureKind.InvalidBody)]
    [InlineData(503, VcsFailureKind.Transient)]
    [InlineData(302, VcsFailureKind.Unexpected)]
    public async Task AnErrorStatusMapsToItsFailureKind(int status, VcsFailureKind expected)
    {
        _handler.On(HttpMethod.Post, ThreadsPath, _ => FakeHttpHandler.Respond(status, """{"message":"nope"}"""));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(expected);
        result.Failure.HttpStatus.Should().Be(status);
        result.Failure.Message.Should().NotContain("nope", "bodies are never put into a message");
    }

    [Fact]
    public async Task TooManyRequestsIsRateLimitedForTheRetryAfterSeconds()
    {
        _handler.On(HttpMethod.Post, ThreadsPath, _ => FakeHttpHandler.Respond(429, "{}", ("Retry-After", "12")));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.RateLimited);
        result.Failure.RetryAfter.Should().Be(TimeSpan.FromSeconds(12));
    }

    private void GivenSelf() =>
        _handler.On(HttpMethod.Get, "/fabrikam/_apis/connectionData",
            _ => FakeHttpHandler.Respond(200, $$$"""{"authenticatedUser":{"id":"{{{SelfId}}}","providerDisplayName":"Project Collection Build Service"}}"""));

    private static string Threads(params (long Id, string Content, string AuthorId, bool ThreadDeleted, bool CommentDeleted)[] threads) =>
        JsonSerializer.Serialize(new
        {
            value = threads.Select(t => new
            {
                id = t.Id,
                isDeleted = t.ThreadDeleted,
                comments = new[] { new { id = 1, content = t.Content, isDeleted = t.CommentDeleted, author = new { id = t.AuthorId } } },
            }),
            count = threads.Length,
        });

    private static VcsCommentRef Ref(long threadId, long commentId, string repositoryId = RepositoryId) =>
        new($$"""{"repositoryId":"{{repositoryId}}","threadId":{{threadId}},"commentId":{{commentId}}}""");
}
