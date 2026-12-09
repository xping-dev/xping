// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e tests/Xping.Providers.Tests/VcsIntegration/GitLabVcsProviderContractTests.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;

using Xping.Providers.Comments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.GitLab.Tests;

/// <summary>
/// The GitLab comment client against recorded GitLab responses (Spec 035 §9.2, §10). The project is
/// resolved (id 42) unless a test is about the path form.
/// </summary>
public sealed class GitLabVcsProviderContractTests : IDisposable
{
    private const string Token = "glpat-project-token";
    private const string NotesPath = "/api/v4/projects/42/merge_requests/7/notes";
    private const string Marker = "<!-- xping:check -->";
    private const long SelfId = 77;

    private readonly FakeHttpHandler _handler = new();
    private readonly HttpClient _http;
    private readonly GitLabVcsProvider _sut;
    private readonly VcsRepositoryRef _repo = new(CiProvider.GitLab, new Uri("https://gitlab.example/api/v4"), "a/b/c/d", "proj", "42");
    private readonly VcsCredential _credential = new(Token);

    public GitLabVcsProviderContractTests()
    {
        _http = new HttpClient(_handler);
        _sut = new GitLabVcsProvider(_http, new FakeTimeProvider());
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
    }

    [Fact]
    public async Task ANestedNamespaceResolvesAsOneEscapedSegmentToTheProjectId()
    {
        _handler.On(HttpMethod.Get, "/api/v4/projects/a%2Fb%2Fc%2Fd%2Fproj",
            _ => FakeHttpHandler.Respond(200, """{"id":42,"path_with_namespace":"a/b/c/d/proj"}"""));

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(_repo with { ExternalRepositoryId = null }, _credential, TestContext.Current.CancellationToken);

        result.Value!.ExternalRepositoryId.Should().Be("42");
        RecordedRequest sent = _handler.Requests.Single();
        sent.PrivateToken.Should().Be(Token);
        sent.Authorization.Should().BeNull();
        sent.UserAgent.Should().StartWith("xping/");
    }

    [Fact]
    public async Task AProjectThatIsNotVisibleIsNotFound()
    {
        _handler.On(HttpMethod.Get, "/api/v4/projects/a%2Fb%2Fc%2Fd%2Fproj", _ => FakeHttpHandler.Respond(404, """{"message":"404 Project Not Found"}"""));

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(_repo with { ExternalRepositoryId = null }, _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.NotFound);
    }

    [Fact]
    public async Task ACreatedCommentReturnsProjectAndNoteIdAsTheReference()
    {
        _handler.On(HttpMethod.Post, NotesPath, _ => FakeHttpHandler.Respond(201, """{"id":987,"project_id":42,"body":"…","system":false}"""));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Value!.Json.Should().Be("""{"projectId":42,"noteId":987}""");
        JsonDocument.Parse(_handler.Requests.Single().Body!).RootElement.GetProperty("body").GetString().Should().Be("hello");
    }

    [Fact]
    public async Task AnUpdatePutsTheNoteOfTheReferencedProject()
    {
        _handler.On(HttpMethod.Put, "/api/v4/projects/43/merge_requests/7/notes/987", _ => FakeHttpHandler.Respond(200));

        VcsCallResult result = await _sut.UpdateCommentAsync(_repo, 7, Ref(43, 987), "edited", _credential, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task UpdatingWithAGitHubReferenceIsUnexpectedWithoutACall()
    {
        VcsCallResult result = await _sut.UpdateCommentAsync(_repo, 7, new VcsCommentRef("""{"commentId":5}"""), "edited", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task AReRunUpdatesTheSameComment()
    {
        GivenSelf();
        _handler.On(HttpMethod.Post, NotesPath, _ => FakeHttpHandler.Respond(201, """{"id":987,"project_id":42}"""));
        VcsCallResult<VcsCommentRef> created = await _sut.CreateCommentAsync(_repo, 7, Marker + "\nfirst", _credential, TestContext.Current.CancellationToken);

        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200, Notes((987, Marker + "\nfirst", SelfId, false))));
        _handler.On(HttpMethod.Put, NotesPath + "/987", _ => FakeHttpHandler.Respond(200));
        VcsCallResult<VcsComment?> found = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);
        VcsCallResult updated = await _sut.UpdateCommentAsync(_repo, 7, found.Value!.Ref, Marker + "\nsecond", _credential, TestContext.Current.CancellationToken);

        found.Value.Ref.Should().Be(created.Value);
        updated.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task TheNewestOwnCommentIsFound()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200, Notes(
            (902, "reply", 5, false),
            (901, Marker + " newest", SelfId, false),
            (900, Marker + " older", SelfId, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Ref.Json.Should().Be("""{"projectId":42,"noteId":901}""");
        _handler.Requests[^1].Uri.Query.Should().Contain("sort=desc").And.Contain("order_by=created_at");
    }

    [Fact]
    public async Task OwnCommentOnTheSecondPageIsFound()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200,
            JsonSerializer.Serialize(Enumerable.Range(1, 100).Select(i => Note(i, "other", 5, false)))), query: "&page=1");
        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200, Notes((901, Marker, SelfId, false))), query: "&page=2");

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Ref.Json.Should().Be("""{"projectId":42,"noteId":901}""");
    }

    [Fact]
    public async Task OnlyOwnCommentsAreFound()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200, Notes(
            (902, Marker + " forged", 5, false),
            (901, Marker + " mine", SelfId, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Ref.Json.Should().Be("""{"projectId":42,"noteId":901}""");
    }

    [Fact]
    public async Task ASystemNoteIsSkipped()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200, Notes((1, Marker, SelfId, true))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task TheMarkerMustStartTheBody()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200, Notes((1, "report\n" + Marker, SelfId, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task FindReturnsTheBody()
    {
        GivenSelf();
        _handler.On(HttpMethod.Get, NotesPath, _ => FakeHttpHandler.Respond(200, Notes((1, Marker + "\nbody", SelfId, false))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Body.Should().Be(Marker + "\nbody");
    }

    [Theory]
    [InlineData("https://gitlab.com/api/v4")]
    [InlineData("https://git.example/gitlab/api/v4/")]
    public async Task EveryCallGoesToTheApiUrl(string apiRoot)
    {
        ArgumentNullException.ThrowIfNull(apiRoot);
        VcsRepositoryRef repo = _repo with { ApiUrl = new Uri(apiRoot), ExternalRepositoryId = null };
        string root = apiRoot.TrimEnd('/');
        string prefix = new Uri(root).AbsolutePath;
        _handler.On(HttpMethod.Get, prefix + "/projects/a%2Fb%2Fc%2Fd%2Fproj", _ => FakeHttpHandler.Respond(200, """{"id":42}"""));
        _handler.On(HttpMethod.Get, prefix + "/user", _ => FakeHttpHandler.Respond(200, $$"""{"id":{{SelfId}}}"""));
        _handler.On(HttpMethod.Get, prefix + "/projects/42/merge_requests/7/notes", _ => FakeHttpHandler.Respond(200, "[]"));
        _handler.On(HttpMethod.Post, prefix + "/projects/42/merge_requests/7/notes", _ => FakeHttpHandler.Respond(201, """{"id":1,"project_id":42}"""));
        _handler.On(HttpMethod.Put, prefix + "/projects/42/merge_requests/7/notes/1", _ => FakeHttpHandler.Respond(200));

        VcsRepositoryRef resolved = (await _sut.ResolveRepositoryAsync(repo, _credential, TestContext.Current.CancellationToken)).Value!;
        await _sut.FindOwnCommentAsync(resolved, 7, Marker, _credential, TestContext.Current.CancellationToken);
        await _sut.CreateCommentAsync(resolved, 7, "x", _credential, TestContext.Current.CancellationToken);
        await _sut.UpdateCommentAsync(resolved, 7, Ref(42, 1), "y", _credential, TestContext.Current.CancellationToken);

        _handler.Requests.Should().HaveCount(5);
        _handler.Requests.Should().AllSatisfy(r =>
        {
            r.Uri.AbsoluteUri.Should().StartWith(root + "/");
            r.Uri.AbsolutePath.Should().NotContain("//").And.NotContain("v4/api/v4");
        });
    }

    [Theory]
    [InlineData(401, VcsFailureKind.Unauthorized)]
    [InlineData(403, VcsFailureKind.Forbidden)]
    [InlineData(404, VcsFailureKind.NotFound)]
    [InlineData(400, VcsFailureKind.InvalidBody)]
    [InlineData(422, VcsFailureKind.InvalidBody)]
    [InlineData(502, VcsFailureKind.Transient)]
    public async Task AnErrorStatusMapsToItsFailureKind(int status, VcsFailureKind expected)
    {
        _handler.On(HttpMethod.Post, NotesPath, _ => FakeHttpHandler.Respond(status, """{"message":"nope"}"""));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(expected);
        result.Failure.HttpStatus.Should().Be(status);
        result.Failure.Message.Should().NotContain("nope", "bodies are never put into a message");
    }

    [Fact]
    public async Task TooManyRequestsIsRateLimitedForTheRetryAfterSeconds()
    {
        _handler.On(HttpMethod.Post, NotesPath, _ => FakeHttpHandler.Respond(429, "{}", ("Retry-After", "30")));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.RateLimited);
        result.Failure.RetryAfter.Should().Be(TimeSpan.FromSeconds(30));
    }

    private void GivenSelf() =>
        _handler.On(HttpMethod.Get, "/api/v4/user", _ => FakeHttpHandler.Respond(200, $$"""{"id":{{SelfId}},"username":"project_42_bot"}"""));

    private static object Note(long id, string body, long authorId, bool system) =>
        new { id, body, system, project_id = 42, author = new { id = authorId } };

    private static string Notes(params (long Id, string Body, long AuthorId, bool System)[] notes) =>
        JsonSerializer.Serialize(notes.Select(n => Note(n.Id, n.Body, n.AuthorId, n.System)));

    private static VcsCommentRef Ref(long projectId, long noteId) =>
        new($$"""{"projectId":{{projectId}},"noteId":{{noteId}}}""");
}
