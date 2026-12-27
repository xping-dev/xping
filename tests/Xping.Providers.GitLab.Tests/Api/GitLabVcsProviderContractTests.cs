// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e tests/Xping.Providers.Tests/VcsIntegration/GitLabVcsProviderContractTests.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;

using Xping.Providers.Comments;
using Xping.Session.Models.Runs;
using Xping.Testing;
using Xping.Testing.Providers;

namespace Xping.Providers.GitLab.Tests.Api;

/// <summary>
/// The GitLab note client (Spec 035 §9.2, §10) against the responses recorded on gitlab.com (Spec 049 §8):
/// MR !1 of the fixture project, whose notes hold Xping's note, the maintainer's note with the marker, two
/// by GitLabDuo and two system notes. The project is resolved unless a test is about resolution.
/// </summary>
public sealed class GitLabVcsProviderContractTests : IDisposable
{
    private const string Fixtures = "gitlab";
    private const string Token = "glpat-project-token";
    private const string Marker = "<!-- xping:check -->";
    private const string ProjectId = "90797294";
    private const int Mr = 1;
    private const string Notes = "/api/v4/projects/" + ProjectId + "/merge_requests/1/notes";
    private const string Page1 = "GET " + Notes + "?per_page=100&order_by=created_at&sort=desc&page=1";
    private const string Page2 = "GET " + Notes + "?per_page=100&order_by=created_at&sort=desc&page=2";
    private const string OwnRef = """{"projectId":90797294,"noteId":4582907158}""";

    private static readonly VcsRepositoryRef Repo =
        new(CiProvider.GitLab, new Uri("https://gitlab.com/api/v4"), "xping-fixtures", "context-fixtures", ProjectId);

    private static readonly VcsCredential Credential = new(Token);

    private readonly RecordedApi _api = new(Fixtures);
    private readonly HttpClient _http;
    private readonly GitLabVcsProvider _sut;

    public GitLabVcsProviderContractTests()
    {
        _http = new HttpClient(_api);
        _sut = new GitLabVcsProvider(_http, new FakeTimeProvider());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _api.Dispose();
    }

    // ---- Resolving the project ----

    [Fact]
    public async Task TheProjectPathResolvesAsOneEscapedSegmentToTheProjectId()
    {
        _api.Serve("project");

        VcsCallResult<VcsRepositoryRef> result = await _sut.ResolveRepositoryAsync(Repo with { ExternalRepositoryId = null }, Credential, Ct);

        result.Value!.ExternalRepositoryId.Should().Be(ProjectId);
    }

    [Fact]
    public async Task ANestedNamespaceIsOneEscapedSegment()
    {
        _api.Serve("project", "GET /api/v4/projects/a%2Fb%2Fc%2Fd%2Fproj");

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(Repo with { Owner = "a/b/c/d", Name = "proj", ExternalRepositoryId = null }, Credential, Ct);

        result.Value!.ExternalRepositoryId.Should().Be(ProjectId);
    }

    [Fact]
    public async Task APrivateProjectTheTokenCannotSeeIsNotFound()
    {
        // GitLab answers 404, not 401, so as not to tell a private project exists.
        _api.Serve("unauthenticated");

        VcsCallResult<VcsRepositoryRef> result =
            await _sut.ResolveRepositoryAsync(Repo with { Name = "private-fixtures", ExternalRepositoryId = null }, Credential, Ct);

        result.Failure!.Kind.Should().Be(VcsFailureKind.NotFound);
    }

    // ---- Creating and updating ----

    [Fact]
    public async Task ACreatedCommentReturnsProjectAndNoteIdAsTheReference()
    {
        _api.Serve("note-created");

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(Repo, Mr, Marker + "\nfirst", Credential, Ct);

        result.Value!.Json.Should().Be(OwnRef);
    }

    [Fact]
    public async Task TheBodyIsSentAsJson()
    {
        // RecordedApi keeps no bodies: this one call goes through the handler that does.
        using FakeHttpHandler handler = new();
        handler.On(HttpMethod.Post, Notes, _ => FakeHttpHandler.Respond(201, RecordedApi.Body(Fixtures, "note-created").ToJsonString()));
        using HttpClient http = new(handler);

        await new GitLabVcsProvider(http, new FakeTimeProvider()).CreateCommentAsync(Repo, Mr, "hello", Credential, Ct);

        JsonDocument.Parse(handler.Requests.Single().Body!).RootElement.GetProperty("body").GetString().Should().Be("hello");
    }

    [Fact]
    public async Task AnUpdatePutsTheNoteOfTheReferencedProject()
    {
        _api.Serve("note-updated");

        VcsCallResult result = await _sut.UpdateCommentAsync(Repo, Mr, new VcsCommentRef(OwnRef), Marker + "\nedited", Credential, Ct);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task AnotherProjectsNoteIsPutThere()
    {
        _api.Serve("note-updated", "PUT /api/v4/projects/43/merge_requests/1/notes/987");

        VcsCallResult result =
            await _sut.UpdateCommentAsync(Repo, Mr, new VcsCommentRef("""{"projectId":43,"noteId":987}"""), "edited", Credential, Ct);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task UpdatingWithAGitHubReferenceIsUnexpectedWithoutACall()
    {
        VcsCallResult result = await _sut.UpdateCommentAsync(Repo, Mr, new VcsCommentRef("""{"commentId":5}"""), "edited", Credential, Ct);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
        _api.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task AReRunUpdatesTheSameComment()
    {
        _api.Serve("note-created").Serve("user").Serve("notes").Serve("note-updated");

        VcsCallResult<VcsCommentRef> created = await _sut.CreateCommentAsync(Repo, Mr, Marker + "\nfirst", Credential, Ct);
        VcsCallResult<VcsComment?> found = await _sut.FindOwnCommentAsync(Repo, Mr, Marker, Credential, Ct);
        VcsCallResult updated = await _sut.UpdateCommentAsync(Repo, Mr, found.Value!.Ref, Marker + "\nedited", Credential, Ct);

        found.Value.Ref.Should().Be(created.Value);
        updated.IsSuccess.Should().BeTrue();
    }

    // ---- Finding the own note ----

    [Fact]
    public async Task TheNewestOwnCommentIsFound()
    {
        // An older own note under the recorded one: the newest, first in sort=desc, wins.
        JsonArray notes = RecordedNotes();
        JsonNode older = notes[0]!.DeepClone();
        older["id"] = 1;
        notes.Add(older);
        _api.Serve("user").On(Page1, 200, notes.ToJsonString());

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(Repo, Mr, Marker, Credential, Ct);

        result.Value!.Ref.Json.Should().Be(OwnRef);
    }

    [Fact]
    public async Task OwnCommentOnTheSecondPageIsFound()
    {
        JsonArray others = [];
        JsonNode other = RecordedNotes()[1]!;
        for (int i = 0; i < 100; i++)
            others.Add(other.DeepClone());
        JsonArray own = [RecordedNotes()[0]!.DeepClone()];
        _api.Serve("user").On(Page1, 200, others.ToJsonString()).On(Page2, 200, own.ToJsonString());

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(Repo, Mr, Marker, Credential, Ct);

        result.Value!.Ref.Json.Should().Be(OwnRef);
    }

    [Fact]
    public async Task OnlyOwnCommentsAreFound()
    {
        // The maintainer's note starts with the marker too: without Xping's own, nothing is found.
        JsonArray notes = RecordedNotes();
        notes.RemoveAt(0);
        _api.Serve("user").On(Page1, 200, notes.ToJsonString());

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(Repo, Mr, Marker, Credential, Ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task ASystemNoteIsSkipped()
    {
        JsonArray notes = RecordedNotes();
        notes[0]!["system"] = true;
        _api.Serve("user").On(Page1, 200, notes.ToJsonString());

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(Repo, Mr, Marker, Credential, Ct);

        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task TheMarkerMustStartTheBody()
    {
        JsonArray notes = RecordedNotes();
        notes[0]!["body"] = "report\n" + Marker;
        _api.Serve("user").On(Page1, 200, notes.ToJsonString());

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(Repo, Mr, Marker, Credential, Ct);

        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task FindReturnsTheBody()
    {
        _api.Serve("user").Serve("notes");

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(Repo, Mr, Marker, Credential, Ct);

        result.Value!.Body.Should().Be(Marker + "\nedited");
    }

    [Fact]
    public async Task OnePageShorterThanThePageSizeIsTheLast()
    {
        _api.Serve("user").Serve("notes");

        await _sut.FindOwnCommentAsync(Repo, Mr, "<!-- not there -->", Credential, Ct);

        _api.Requests.Should().HaveCount(2);
    }

    // ---- Where requests go and what they carry (Spec 049 §7) ----

    [Theory]
    [InlineData("https://gitlab.com/api/v4")]
    [InlineData("https://git.example/gitlab/api/v4/")]
    public async Task EveryCallGoesToTheApiUrl(string apiRoot)
    {
        ArgumentNullException.ThrowIfNull(apiRoot);
        string root = apiRoot.TrimEnd('/');
        string prefix = new Uri(root).AbsolutePath;
        string At(string recorded) => recorded.Replace(" /api/v4", " " + prefix, StringComparison.Ordinal);
        foreach (string name in new[] { "project", "user", "notes", "note-created", "note-updated" })
            _api.Serve(name, At(Request(name)));

        await RunEveryOperationAsync(Repo with { ApiUrl = new Uri(apiRoot) });

        _api.Requests.Should().HaveCount(5).And.AllSatisfy(r =>
        {
            string uri = r[(r.IndexOf(' ', StringComparison.Ordinal) + 1)..];
            uri.Should().StartWith(root + "/");
            new Uri(uri).AbsolutePath.Should().NotContain("//").And.NotContain("v4/api/v4");
        });
    }

    [Fact]
    public async Task EveryRequestCarriesTheUserAgent()
    {
        await RunEveryRecordedOperationAsync();

        _api.Headers.Should().HaveCount(5).And.AllSatisfy(h => h.Should().MatchRegex(@"(?m)^User-Agent: xping/\S+\r?$"));
    }

    [Fact]
    public async Task TheTokenGoesInPrivateToken()
    {
        await RunEveryRecordedOperationAsync();

        _api.Headers.Should().HaveCount(5).And.AllSatisfy(h =>
        {
            h.Should().MatchRegex($@"(?m)^PRIVATE-TOKEN: {Token}\r?$");
            h.Should().NotContain("Authorization:", "an authenticating proxy may own that header (Spec 049 §7)");
        });
    }

    [Fact]
    public async Task NoRequestCarriesAJobToken()
    {
        await RunEveryRecordedOperationAsync();

        _api.Headers.Should().HaveCount(5).And.AllSatisfy(h => h.Should().NotContain("JOB-TOKEN"));
    }

    // ---- Failures ----

    [Theory]
    [InlineData("notes-forbidden", VcsFailureKind.Forbidden, 403)]
    [InlineData("job-token-note", VcsFailureKind.Unauthorized, 401)]
    [InlineData("rate-limited", VcsFailureKind.RateLimited, 429)]
    public async Task ARefusedNoteSaysWhy(string recorded, VcsFailureKind kind, int status)
    {
        _api.Serve(recorded);

        VcsCallResult<VcsCommentRef> created = await _sut.CreateCommentAsync(Repo, Mr, "refused", Credential, Ct);

        (created.Failure!.Kind, created.Failure.HttpStatus).Should().Be((kind, status));
    }

    [Fact]
    public async Task TooManyRequestsIsRateLimitedForTheRetryAfterSeconds()
    {
        _api.Serve("rate-limited");

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(Repo, Mr, "hello", Credential, Ct);

        result.Failure!.RetryAfter.Should().Be(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task ARedirectIsAFailure()
    {
        // The CLI's handler never follows one (Spec 047 §7); the client must not take a 301 for an answer.
        _api.Serve("redirect");

        VcsCallResult<VcsComment?> result =
            await _sut.FindOwnCommentAsync(Repo with { ApiUrl = new Uri("http://gitlab.com/api/v4") }, Mr, Marker, Credential, Ct);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
        _api.Requests.Should().ContainSingle();
    }

    [Theory]
    [InlineData(400, VcsFailureKind.InvalidBody)]
    [InlineData(422, VcsFailureKind.InvalidBody)]
    [InlineData(502, VcsFailureKind.Transient)]
    public async Task AnErrorStatusMapsToItsFailureKind(int status, VcsFailureKind expected)
    {
        _api.On("POST " + Notes, status, """{"message":"nope"}""");

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(Repo, Mr, "hello", Credential, Ct);

        result.Failure!.Kind.Should().Be(expected);
        result.Failure.HttpStatus.Should().Be(status);
        result.Failure.Message.Should().NotContain("nope", "bodies are never put into a message");
    }

    [Fact]
    public async Task ACreatedNoteWithoutAProjectIdOnAnUnresolvedProjectIsUnexpected()
    {
        JsonNode created = RecordedApi.Body(Fixtures, "note-created");
        created.AsObject().Remove("project_id");
        _api.On("POST /api/v4/projects/xping-fixtures%2Fcontext-fixtures/merge_requests/1/notes", 201, created.ToJsonString());

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(Repo with { ExternalRepositoryId = null }, Mr, "x", Credential, Ct);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
    }

    private async Task RunEveryRecordedOperationAsync()
    {
        _api.Serve("project").Serve("user").Serve("notes").Serve("note-created").Serve("note-updated");
        await RunEveryOperationAsync(Repo);
    }

    private async Task RunEveryOperationAsync(VcsRepositoryRef repo)
    {
        VcsRepositoryRef resolved = (await _sut.ResolveRepositoryAsync(repo with { ExternalRepositoryId = null }, Credential, Ct)).Value!;
        await _sut.FindOwnCommentAsync(resolved, Mr, Marker, Credential, Ct);
        await _sut.CreateCommentAsync(resolved, Mr, Marker + "\nfirst", Credential, Ct);
        await _sut.UpdateCommentAsync(resolved, Mr, new VcsCommentRef(OwnRef), Marker + "\nedited", Credential, Ct);
    }

    private static JsonArray RecordedNotes() => RecordedApi.Body(Fixtures, "notes").AsArray();

    private static string Request(string name) =>
        JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("samples", "providers", Fixtures, "api", name + ".json")))!["request"]!.GetValue<string>();
}
