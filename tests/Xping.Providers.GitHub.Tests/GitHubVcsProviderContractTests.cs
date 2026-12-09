// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e tests/Xping.Providers.Tests/VcsIntegration/GitHubVcsProviderContractTests.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Globalization;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;

using Xping.Providers.Comments;
using Xping.Session.Models.Runs;
using Xping.Testing.Providers;

namespace Xping.Providers.GitHub.Tests;

/// <summary>The GitHub comment client against recorded GitHub responses (Spec 035 §9.2, §10).</summary>
public sealed class GitHubVcsProviderContractTests : IDisposable
{
    private const string Token = "ghs_installation_token";
    private const string Marker = "<!-- xping:check -->";
    private const string CommentsPath = "/repos/acme%20corp/api/issues/7/comments";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 18, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHttpHandler _handler = new();
    private readonly HttpClient _http;
    private readonly GitHubVcsProvider _sut;
    private readonly VcsRepositoryRef _repo = new(CiProvider.GitHub, new Uri("https://api.github.com"), "acme corp", "api", null);
    private readonly VcsCredential _credential = new(Token);

    public GitHubVcsProviderContractTests()
    {
        _http = new HttpClient(_handler);
        _sut = new GitHubVcsProvider(_http, _time);
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
    }

    [Fact]
    public async Task ACreatedCommentReturnsItsIdAsTheReference()
    {
        _handler.On(HttpMethod.Post, CommentsPath, _ => FakeHttpHandler.Respond(201, """{"id":123456789,"body":"…"}"""));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        CommentId(result.Value!).Should().Be(123456789);
        RecordedRequest sent = _handler.Requests.Single();
        sent.Authorization.Should().Be($"Bearer {Token}");
        sent.UserAgent.Should().StartWith("xping/");
        JsonDocument.Parse(sent.Body!).RootElement.GetProperty("body").GetString().Should().Be("hello");
    }

    [Fact]
    public async Task UpdatingAGoneCommentIsNotFound()
    {
        _handler.On(HttpMethod.Patch, "/repos/acme%20corp/api/issues/comments/55", _ => FakeHttpHandler.Respond(404));

        VcsCallResult result = await _sut.UpdateCommentAsync(_repo, 7, Ref(55), "edited", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.NotFound);
    }

    [Fact]
    public async Task AReRunUpdatesTheSameComment()
    {
        _handler.On(HttpMethod.Get, "/user", _ => FakeHttpHandler.Respond(403));
        _handler.On(HttpMethod.Post, CommentsPath, _ => FakeHttpHandler.Respond(201, """{"id":900}"""));
        VcsCallResult<VcsCommentRef> created = await _sut.CreateCommentAsync(_repo, 7, Marker + "\nfirst", _credential, TestContext.Current.CancellationToken);

        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments((900, Marker + "\nfirst", "github-actions[bot]", "Bot"))));
        _handler.On(HttpMethod.Patch, "/repos/acme%20corp/api/issues/comments/900", _ => FakeHttpHandler.Respond(200));
        VcsCallResult<VcsComment?> found = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);
        VcsCallResult updated = await _sut.UpdateCommentAsync(_repo, 7, found.Value!.Ref, Marker + "\nsecond", _credential, TestContext.Current.CancellationToken);

        found.Value.Ref.Should().Be(created.Value);
        updated.IsSuccess.Should().BeTrue();
        JsonDocument.Parse(_handler.Requests[^1].Body!).RootElement.GetProperty("body").GetString().Should().Be(Marker + "\nsecond");
    }

    [Fact]
    public async Task TheNewestOwnCommentIsFound()
    {
        // Page 1 names page 5 as the last: the walk reads 5, then 4, newest at the end of each.
        GivenUser("xping-bot");
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments((1, Marker + " oldest", "xping-bot", "User")),
            ("Link", "<https://api.github.com/repositories/1/issues/7/comments?per_page=100&page=2>; rel=\"next\", " +
                     "<https://api.github.com/repositories/1/issues/7/comments?per_page=100&page=5>; rel=\"last\"")), query: "&page=1");
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments((500, "chatter", "someone", "User"))), query: "&page=5");
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments(
            (400, Marker + " older", "xping-bot", "User"),
            (401, Marker + " newest", "xping-bot", "User"),
            (402, "reply", "someone", "User"))), query: "&page=4");

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        CommentId(result.Value!.Ref).Should().Be(401);
        _handler.Requests.Select(r => r.Uri.Query).Should().Equal(
            "", "?per_page=100&page=1", "?per_page=100&page=5", "?per_page=100&page=4");
    }

    [Fact]
    public async Task OnlyThreePagesAreScanned()
    {
        GivenUser("xping-bot");
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, "[]"));
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments((1, Marker, "xping-bot", "User")),
            ("Link", "<https://api.github.com/x?page=9>; rel=\"last\"")), query: "&page=1");

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
        _handler.Requests.Select(r => r.Uri.Query).Should().Equal(
            "", "?per_page=100&page=1", "?per_page=100&page=9", "?per_page=100&page=8", "?per_page=100&page=7");
    }

    [Fact]
    public async Task OnlyOwnCommentsAreFound()
    {
        GivenUser("xping-bot");
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments(
            (1, Marker + " mine", "Xping-Bot", "User"),
            (2, Marker + " forged", "attacker", "User"))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        CommentId(result.Value!.Ref).Should().Be(1);
    }

    [Fact]
    public async Task AnInstallationTokenTakesABotAuthorButNeverAUser()
    {
        _handler.On(HttpMethod.Get, "/user", _ => FakeHttpHandler.Respond(403, """{"message":"Resource not accessible by integration"}"""));
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments(
            (1, Marker + " bot", "github-actions[bot]", "Bot"),
            (2, Marker + " forged", "attacker", "User"))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        CommentId(result.Value!.Ref).Should().Be(1);
    }

    [Fact]
    public async Task AUserAuthorIsNeverTakenWithAnInstallationToken()
    {
        _handler.On(HttpMethod.Get, "/user", _ => FakeHttpHandler.Respond(403));
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments((2, Marker, "attacker", "User"))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task TheMarkerMustStartTheBody()
    {
        GivenUser("xping-bot");
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments((1, "quoting " + Marker, "xping-bot", "User"))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task FindReturnsTheBody()
    {
        GivenUser("xping-bot");
        _handler.On(HttpMethod.Get, CommentsPath, _ => FakeHttpHandler.Respond(200, Comments((1, Marker + "\n### ✅ Xping: passed", "xping-bot", "User"))));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Value!.Body.Should().Be(Marker + "\n### ✅ Xping: passed");
    }

    [Fact]
    public async Task ABadTokenFailsTheFind()
    {
        _handler.On(HttpMethod.Get, "/user", _ => FakeHttpHandler.Respond(401));

        VcsCallResult<VcsComment?> result = await _sut.FindOwnCommentAsync(_repo, 7, Marker, _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unauthorized);
    }

    [Theory]
    [InlineData("https://api.github.com")]
    [InlineData("https://ghes.example/api/v3")]
    [InlineData("https://ghes.example/api/v3/")]
    public async Task EveryCallGoesToTheApiUrl(string apiRoot)
    {
        ArgumentNullException.ThrowIfNull(apiRoot);
        VcsRepositoryRef repo = _repo with { ApiUrl = new Uri(apiRoot), Owner = "acme", Name = "api" };
        string root = apiRoot.TrimEnd('/');
        string prefix = new Uri(root).AbsolutePath.TrimEnd('/');
        _handler.On(HttpMethod.Get, prefix + "/user", _ => FakeHttpHandler.Respond(403));
        _handler.On(HttpMethod.Get, prefix + "/repos/acme/api/issues/7/comments", _ => FakeHttpHandler.Respond(200, "[]"));
        _handler.On(HttpMethod.Post, prefix + "/repos/acme/api/issues/7/comments", _ => FakeHttpHandler.Respond(201, """{"id":1}"""));
        _handler.On(HttpMethod.Patch, prefix + "/repos/acme/api/issues/comments/1", _ => FakeHttpHandler.Respond(200));

        await _sut.FindOwnCommentAsync(repo, 7, Marker, _credential, TestContext.Current.CancellationToken);
        await _sut.CreateCommentAsync(repo, 7, "x", _credential, TestContext.Current.CancellationToken);
        await _sut.UpdateCommentAsync(repo, 7, Ref(1), "y", _credential, TestContext.Current.CancellationToken);

        _handler.Requests.Should().HaveCount(4);
        _handler.Requests.Should().AllSatisfy(r =>
        {
            r.Uri.AbsoluteUri.Should().StartWith(root + "/");
            r.Uri.AbsolutePath.Should().NotContain("//").And.NotContain("v3/v3");
        });
    }

    [Fact]
    public async Task ABodyAtTheBudgetIsAccepted()
    {
        string body = Marker + "\n" + new string('x', 60_000 - Marker.Length - 1);
        _handler.On(HttpMethod.Post, CommentsPath, request =>
            JsonDocument.Parse(request.Body!).RootElement.GetProperty("body").GetString()!.Length <= 65_536
                ? FakeHttpHandler.Respond(201, """{"id":1}""")
                : FakeHttpHandler.Respond(422));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, body, _credential, TestContext.Current.CancellationToken);

        body.Length.Should().Be(60_000);
        result.IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(401, VcsFailureKind.Unauthorized)]
    [InlineData(403, VcsFailureKind.Forbidden)]
    [InlineData(404, VcsFailureKind.NotFound)]
    [InlineData(422, VcsFailureKind.InvalidBody)]
    [InlineData(400, VcsFailureKind.InvalidBody)]
    [InlineData(503, VcsFailureKind.Transient)]
    [InlineData(409, VcsFailureKind.Unexpected)]
    [InlineData(302, VcsFailureKind.Unexpected)]
    public async Task AnErrorStatusMapsToItsFailureKind(int status, VcsFailureKind expected)
    {
        _handler.On(HttpMethod.Post, CommentsPath, _ => FakeHttpHandler.Respond(status, """{"message":"nope"}"""));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(expected);
        result.Failure.HttpStatus.Should().Be(status);
        result.Failure.Message.Should().NotContain("nope", "bodies are never put into a message");
    }

    [Fact]
    public async Task TooManyRequestsIsRateLimitedForTheRetryAfterSeconds()
    {
        _handler.On(HttpMethod.Post, CommentsPath, _ => FakeHttpHandler.Respond(429, "{}", ("retry-after", "7")));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.RateLimited);
        result.Failure.Message.Should().Be("Creating the GitHub comment returned HTTP 429");
        result.Failure.RetryAfter.Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public async Task ForbiddenWithNoQuotaLeftIsRateLimitedUntilTheReset()
    {
        long reset = _time.GetUtcNow().AddSeconds(90).ToUnixTimeSeconds();
        _handler.On(HttpMethod.Post, CommentsPath, _ => FakeHttpHandler.Respond(403, "{}",
            ("x-ratelimit-remaining", "0"),
            ("x-ratelimit-reset", reset.ToString(CultureInfo.InvariantCulture))));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.RateLimited);
        result.Failure.Message.Should().Be("Creating the GitHub comment returned HTTP 403");
        result.Failure.RetryAfter.Should().Be(TimeSpan.FromSeconds(90));
    }

    [Fact]
    public async Task ASecondaryRateLimitIsRateLimitedNotForbidden()
    {
        _handler.On(HttpMethod.Post, CommentsPath, _ =>
            FakeHttpHandler.Respond(403, """{"message":"You have exceeded a secondary rate limit."}"""));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.RateLimited);
        result.Failure.RetryAfter.Should().BeNull();
    }

    [Fact]
    public async Task AnUnexpectedBodyIsAFailureNotAnException()
    {
        _handler.On(HttpMethod.Post, CommentsPath, _ => FakeHttpHandler.Respond(201, "not json"));

        VcsCallResult<VcsCommentRef> result = await _sut.CreateCommentAsync(_repo, 7, "hello", _credential, TestContext.Current.CancellationToken);

        result.Failure!.Kind.Should().Be(VcsFailureKind.Unexpected);
    }

    private void GivenUser(string login) =>
        _handler.On(HttpMethod.Get, "/user", _ => FakeHttpHandler.Respond(200, $$"""{"login":"{{login}}","type":"User"}"""));

    private static string Comments(params (long Id, string Body, string Login, string Type)[] comments) =>
        JsonSerializer.Serialize(comments.Select(c => new { id = c.Id, body = c.Body, user = new { login = c.Login, type = c.Type } }));

    private static VcsCommentRef Ref(long id) => new($$"""{"commentId":{{id}}}""");

    private static long CommentId(VcsCommentRef comment) =>
        JsonDocument.Parse(comment.Json).RootElement.GetProperty("commentId").GetInt64();
}
