// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Providers.Comments;
using Xping.Session.Models.Environments;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitHub.Tests.Api;

/// <summary>GitHub's lookups against recorded responses (Spec 047 §4–§7, §11).</summary>
public sealed partial class GitHubProviderApiTests : IDisposable
{
    private const string Token = "ghs_thejobstoken";
    private const string Repo = "/repos/xping-fixtures/context-fixtures";
    private const string Attempt = Repo + "/actions/runs/48536118121/attempts/1";
    private const string Run = "GET " + Attempt;
    private const string Jobs = "GET " + Attempt + "/jobs?per_page=100&page=";
    private const string ForkSha = "8023cc341e6028518208f6906a42a309bf6d0228";
    private const string CommitPulls = "GET " + Repo + "/commits/" + ForkSha + "/pulls?per_page=100";
    private const string OpenPulls = "GET " + Repo + "/pulls?state=open&sort=updated&direction=desc&per_page=100&page=";
    private const string Runner = "GitHub Actions 1000000024";

    private static readonly DateTimeOffset RunStart = new(2026, 12, 10, 11, 30, 44, TimeSpan.Zero);
    private static readonly DateTimeOffset JobStart = new(2026, 12, 10, 11, 30, 49, TimeSpan.Zero);

    private static readonly ProviderContext Push = new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = RunEvent.Push,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Repository = "xping-fixtures/context-fixtures",
        RunId = "48536118121",
        RunAttempt = 1,
        Runner = RunnerFacts.Unknown with { Name = Runner },
        Tokens = new TokenPresence(Api: true, HistoryWriter: false),
    };

    private readonly RecordedApi _api = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 11, 31, 0, TimeSpan.Zero));
    private readonly HttpClient _http;

    public GitHubProviderApiTests() => _http = new HttpClient(_api) { Timeout = Timeout.InfiniteTimeSpan };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The workflow_run after a fork's pull request: the payload names no PR.
    private static ProviderContext ForkRelay =>
        new GitHubAdapter().ReadContext(FakeEnvironment.Fixture("github", "workflow-run-fork")).Context;

    public void Dispose()
    {
        _http.Dispose();
        _api.Dispose();
    }

    // ---- Run times (§4) ----

    [Fact]
    public async Task TheRunStartIsThisAttempts()
    {
        _api.Serve("run-attempt-2").Serve("jobs-attempt-2");

        ApiLookup<RunTimes> lookup = await Api(
            Push with { RunAttempt = 2, Runner = Push.Runner with { Name = "GitHub Actions 1000000025" } }).GetRunTimesAsync(Ct);

        Assert.Equal(ApiLookupStatus.Found, lookup.Status);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 11, 31, 49, TimeSpan.Zero), lookup.Value!.RunStartedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 11, 31, 55, TimeSpan.Zero), lookup.Value.JobStartedAt);
    }

    [Fact]
    public async Task TheJobIsTheRunningOneOnThisRunner()
    {
        _api.Serve("run-attempt").Serve("jobs-page-1");

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Equal(ApiLookupStatus.Found, lookup.Status);
        Assert.Empty(lookup.Gaps);
        Assert.Equal(new RunTimes(RunStart, JobStart), lookup.Value);
    }

    [Fact]
    public async Task JobsArePagedUntilTheJobIsFound()
    {
        _api.Serve("run-attempt").On(Jobs + "1", 200, JobsPage(100)).On(Jobs + "2", 200, JobsPage(3, Runner));

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Equal(JobStart, lookup.Value!.JobStartedAt);
        Assert.Equal(3, _api.Requests.Count);
    }

    [Theory]
    [InlineData(false, "job not found in the first 1 000 jobs")]
    [InlineData(true, "more than 1 000 jobs: the match can't be confirmed unique")]
    public async Task PagingStopsAtTenPages(bool match, string reason)
    {
        _api.Serve("run-attempt");
        for (int page = 1; page <= 10; page++)
            _api.On(Jobs + page.ToString(CultureInfo.InvariantCulture), 200, match && page == 4 ? JobsPage(99, Runner) : JobsPage(100));

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Equal(new RunTimes(RunStart, null), lookup.Value);
        Assert.Equal(reason, Assert.Single(lookup.Gaps).Reason);
        Assert.Equal(11, _api.Requests.Count);
    }

    [Theory]
    [InlineData("GitHub Actions 1000000023")]
    [InlineData("github actions 1000000024")]
    [InlineData(null)]
    public async Task NoRunningJobOnThisRunnerLeavesTheJobStartNull(string? runner)
    {
        _api.Serve("run-attempt").Serve("jobs-page-1");

        ApiLookup<RunTimes> lookup = await Api(Push with { Runner = Push.Runner with { Name = runner } }).GetRunTimesAsync(Ct);

        Assert.Equal(ApiLookupStatus.Partial, lookup.Status);
        Assert.Equal(new RunTimes(RunStart, null), lookup.Value);
        Assert.Equal(new LookupGap("JobStartedAt", null, "no running job on this runner", null), Assert.Single(lookup.Gaps));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TwoRunningJobsOnOneRunnerAreAmbiguous(int pages)
    {
        _api.Serve("run-attempt");
        if (pages == 1)
            _api.On(Jobs + "1", 200, JobsPage(0, Runner, Runner));
        else
            _api.On(Jobs + "1", 200, JobsPage(99, Runner)).On(Jobs + "2", 200, JobsPage(0, Runner));

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Null(lookup.Value!.JobStartedAt);
        Assert.Equal("several running jobs on this runner", Assert.Single(lookup.Gaps).Reason);
    }

    [Fact]
    public async Task AForbiddenJobsCallNamesActionsRead()
    {
        _api.Serve("run-attempt").Serve("jobs-forbidden");

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Equal(new LookupGap("JobStartedAt", 403, "forbidden", "actions: read"), Assert.Single(lookup.Gaps));
    }

    [Fact]
    public async Task AFailedJobsCallKeepsTheRunStart()
    {
        _api.Serve("run-attempt").On(Jobs + "1", 404);

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Equal(ApiLookupStatus.Partial, lookup.Status);
        Assert.Equal(new RunTimes(RunStart, null), lookup.Value);
        Assert.Equal(new LookupGap("JobStartedAt", 404, "not found", null), Assert.Single(lookup.Gaps));
    }

    [Fact]
    public async Task AFailedRunCallStillReadsTheJobStart()
    {
        _api.On(Run, 403).Serve("jobs-page-1");

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Equal(new RunTimes(null, JobStart), lookup.Value);
        Assert.Equal(new LookupGap("RunStartedAt", 403, "forbidden", "actions: read"), Assert.Single(lookup.Gaps));
    }

    [Theory]
    [InlineData("\"yesterday\"")]
    [InlineData("\"2026-12-10T11:30:44\"")]
    [InlineData("1796902244")]
    [InlineData("null")]
    public async Task AnUnparseableTimestampReadsAsNull(string value)
    {
        _api.On(Run, 200, $$"""{"run_started_at":{{value}}}""").Serve("jobs-page-1");

        ApiLookup<RunTimes> lookup = await Api(Push).GetRunTimesAsync(Ct);

        Assert.Null(lookup.Value!.RunStartedAt);
        Assert.Equal("unexpected response", Assert.Single(lookup.Gaps).Reason);
    }

    [Theory]
    [InlineData("2026-12-10T12:30:44+01:00")]
    [InlineData("2026-12-10T11:30:44.000Z")]
    public async Task ATimestampIsReadIntoUtc(string value)
    {
        _api.On(Run, 200, $$"""{"run_started_at":"{{value}}"}""").Serve("jobs-page-1");

        RunTimes times = (await Api(Push).GetRunTimesAsync(Ct)).Value!;

        Assert.Equal((RunStart, TimeSpan.Zero), (times.RunStartedAt!.Value, times.RunStartedAt.Value.Offset));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("48536118121", null)]
    [InlineData("../../secrets", 1)]
    public async Task AnUnknownRunCallsNothing(string? runId, int? attempt)
    {
        ApiLookup<RunTimes> lookup = await Api(Push with { RunId = runId, RunAttempt = attempt }).GetRunTimesAsync(Ct);

        Assert.Empty(_api.Requests);
        Assert.Equal(ApiLookupStatus.Failed, lookup.Status);
        Assert.Equal(["RunStartedAt", "JobStartedAt"], lookup.Gaps.Select(gap => gap.Field));
        Assert.All(lookup.Gaps, gap => Assert.Equal("run id or attempt unknown", gap.Reason));
    }

    // ---- Default branch and PR text (§5) ----

    [Fact]
    public async Task TheDefaultBranchComesFromTheRepository()
    {
        _api.Serve("repository");

        ApiLookup<string> lookup = await Api(Push).GetDefaultBranchAsync(Ct);

        Assert.Equal((ApiLookupStatus.Found, "main"), (lookup.Status, lookup.Value));
    }

    [Theory]
    [InlineData("refs/heads/trunk", "trunk")]
    [InlineData("release/1.0", "release/1.0")]
    public async Task ARefsHeadsDefaultBranchIsStripped(string value, string expected)
    {
        _api.On("GET " + Repo, 200, JsonSerializer.Serialize(new { default_branch = value }));

        Assert.Equal(expected, (await Api(Push).GetDefaultBranchAsync(Ct)).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ma\u0007in")]
    [InlineData(null)]
    public async Task AnUnusableDefaultBranchIsAFailure(string? value)
    {
        _api.On("GET " + Repo, 200, JsonSerializer.Serialize(new { default_branch = value }));

        ApiLookup<string> lookup = await Api(Push).GetDefaultBranchAsync(Ct);

        Assert.Null(lookup.Value);
        Assert.Equal(new LookupGap("DefaultBranch", null, "unexpected response", null), Assert.Single(lookup.Gaps));
    }

    [Fact]
    public async Task PullRequestTextComesFromThePull()
    {
        _api.Serve("pull");

        ApiLookup<PullRequestDetails> lookup = await Api(Push with { PullRequest = new PullRequestRef { Number = 1 } }).GetPullRequestTextAsync(Ct);

        Assert.Equal(new PullRequestDetails("Add the login form", "Adds the login form.\n\nCloses #12."), lookup.Value);
    }

    [Fact]
    public async Task AnEmptyDescriptionIsNoGap()
    {
        _api.On("GET " + Repo + "/pulls/1", 200, """{"title":"Add a file","body":null}""");

        ApiLookup<PullRequestDetails> lookup = await Api(Push with { PullRequest = new PullRequestRef { Number = 1 } }).GetPullRequestTextAsync(Ct);

        Assert.Equal((ApiLookupStatus.Found, new PullRequestDetails("Add a file", null)), (lookup.Status, lookup.Value));
        Assert.Empty(lookup.Gaps);
    }

    [Fact]
    public async Task APullRequestFoundByTheLookupCanHaveItsTextRead()
    {
        _api.Serve("commit-pulls-fork").Serve("pulls-open").Serve("pull", "GET " + Repo + "/pulls/3");

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(
            ForkRelay, ContextNeeds.PullRequestOfRun | ContextNeeds.PullRequestText, Api(ForkRelay), Ct);

        Assert.Empty(diagnostics);
        Assert.Equal((3, "Add the login form"), (completed.PullRequest!.Number, completed.PullRequest.Title));
    }

    // ---- The PR of a fork's run (§6) ----

    [Fact]
    public async Task AForkWorkflowRunFindsItsPullRequest()
    {
        _api.Serve("pulls-open", CommitPulls);

        ApiLookup<PullRequestRef> lookup = await Api(ForkRelay).GetPullRequestOfRunAsync(Ct);

        Assert.Equal(ApiLookupStatus.Found, lookup.Status);
        Assert.Equal(
            new PullRequestRef { Number = 3, BaseBranch = "main", HeadBranch = "fix-readme", HeadSha = ForkSha, IsFork = true },
            lookup.Value);
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task TheOpenListIsTriedWhenTheCommitEndpointFindsNothing()
    {
        // As GitHub answers: the commit endpoint lists nothing for a fork's commit.
        _api.Serve("commit-pulls-fork").Serve("pulls-open");

        Assert.Equal(3, (await Api(ForkRelay).GetPullRequestOfRunAsync(Ct)).Value!.Number);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(422)]
    public async Task TheOpenListIsTriedWhenTheCommitIsUnknown(int status)
    {
        _api.On(CommitPulls, status).Serve("pulls-open");

        Assert.Equal(3, (await Api(ForkRelay).GetPullRequestOfRunAsync(Ct)).Value!.Number);
    }

    [Fact]
    public async Task AForbiddenCommitCallFailsTheLookup()
    {
        _api.On(CommitPulls, 403);

        ApiLookup<PullRequestRef> lookup = await Api(ForkRelay).GetPullRequestOfRunAsync(Ct);

        Assert.Equal(ApiLookupStatus.Failed, lookup.Status);
        Assert.Equal(
            new LookupGap("PullRequest", 403, "forbidden", "pull-requests: read and contents: read"), Assert.Single(lookup.Gaps));
        Assert.Single(_api.Requests);
    }

    [Theory]
    [InlineData("head", "someone/context-fixtures")]
    [InlineData("base", "someone/context-fixtures")]
    public async Task APullRequestFromAnotherRepositoryWithTheSameShaIsNotTaken(string side, string repository) =>
        await FindsNoneAsync(pull => pull[side]!["repo"]!["full_name"] = repository);

    [Fact]
    public async Task ADeletedForkNeverMatches() => await FindsNoneAsync(pull => pull["head"]!["repo"] = null);

    [Fact]
    public async Task AClosedPullRequestIsNotTaken() => await FindsNoneAsync(pull => pull["state"] = "closed");

    [Fact]
    public async Task AStaleHeadFindsNothing() =>
        await FindsNoneAsync(pull => pull["head"]!["sha"] = "1111111111111111111111111111111111111111");

    [Fact]
    public async Task APullRequestWithoutANumberIsNotTaken() => await FindsNoneAsync(pull => pull["number"] = -3);

    [Fact]
    public async Task RepositoryNamesMatchInAnyCase()
    {
        _api.On(CommitPulls, 200, OpenList(pull => pull["head"]!["repo"]!["full_name"] = "Contributor/Context-Fixtures"));

        Assert.Equal(3, (await Api(ForkRelay).GetPullRequestOfRunAsync(Ct)).Value!.Number);
    }

    [Fact]
    public async Task TwoMatchingPullRequestsAreAmbiguous()
    {
        JsonArray pulls = RecordedApi.Body("pulls-open").AsArray();
        JsonNode second = ForkPull(pulls).DeepClone();
        second["number"] = 9;
        pulls.Add(second);
        _api.Serve("commit-pulls-fork").On(OpenPulls + "1", 200, pulls.ToJsonString());

        ApiLookup<PullRequestRef> lookup = await Api(ForkRelay).GetPullRequestOfRunAsync(Ct);

        Assert.Null(lookup.Value);
        Assert.Equal("several pull requests have this head", Assert.Single(lookup.Gaps).Reason);
    }

    [Fact]
    public async Task APullRequestReadOnTwoPagesIsOne()
    {
        JsonNode fork = ForkPull(RecordedApi.Body("pulls-open").AsArray());
        JsonArray full = [.. Enumerable.Range(0, 100).Select(_ => fork.DeepClone())];
        _api.Serve("commit-pulls-fork").On(OpenPulls + "1", 200, full.ToJsonString()).Serve("pulls-open", OpenPulls + "2");

        Assert.Equal(3, (await Api(ForkRelay).GetPullRequestOfRunAsync(Ct)).Value!.Number);
    }

    [Fact]
    public async Task TheOpenListStopsAtThreePages()
    {
        string full = "[" + string.Join(',', Enumerable.Repeat("{}", 100)) + "]";
        _api.Serve("commit-pulls-fork").On(OpenPulls + "1", 200, full).On(OpenPulls + "2", 200, full).On(OpenPulls + "3", 200, full);

        ApiLookup<PullRequestRef> lookup = await Api(ForkRelay).GetPullRequestOfRunAsync(Ct);

        Assert.Equal(ApiLookupStatus.NotFound, lookup.Status);
        Assert.Equal(
            "no pull request with this head in the 300 most recently updated open ones", Assert.Single(lookup.Gaps).Reason);
        Assert.Equal(4, _api.Requests.Count);
    }

    [Fact]
    public async Task OneMatchInACutOffListIsTaken()
    {
        JsonArray pulls = [ForkPull(RecordedApi.Body("pulls-open").AsArray()).DeepClone(), .. Enumerable.Range(0, 99).Select(_ => new JsonObject())];
        string full = "[" + string.Join(',', Enumerable.Repeat("{}", 100)) + "]";
        _api.Serve("commit-pulls-fork").On(OpenPulls + "1", 200, full).On(OpenPulls + "2", 200, pulls.ToJsonString()).On(OpenPulls + "3", 200, full);

        Assert.Equal(3, (await Api(ForkRelay).GetPullRequestOfRunAsync(Ct)).Value!.Number);
    }

    [Fact]
    public async Task HeadShaAndForkComeFromThePayload()
    {
        ProviderContext relay = ForkRelay with { TriggeringRun = ForkRelay.TriggeringRun! with { IsFork = false } };
        _api.Serve("pulls-open", CommitPulls);

        PullRequestRef pull = (await Api(relay).GetPullRequestOfRunAsync(Ct)).Value!;

        Assert.Equal((ForkSha, false), (pull.HeadSha, pull.IsFork!.Value));
    }

    [Fact]
    public async Task NoPayloadStringEntersAUrl()
    {
        const string hostile = "evil/../../orgs?x=1#y";
        ProviderContext relay = ForkRelay with
        {
            Branch = hostile,
            TriggeringRun = ForkRelay.TriggeringRun! with { HeadRepository = hostile },
        };
        _api.Serve("commit-pulls-fork").On(OpenPulls + "1", 200, OpenList(pull =>
        {
            pull["head"]!["repo"]!["full_name"] = hostile;
            pull["head"]!["ref"] = hostile;
        }));

        Assert.Equal(3, (await Api(relay).GetPullRequestOfRunAsync(Ct)).Value!.Number);
        Assert.All(_api.Requests, request => Assert.Matches(AllowedRequest(), request));
    }

    // ---- Requests (§7) ----

    [Fact]
    public async Task EveryRequestCarriesTheGitHubHeaders()
    {
        _api.Serve("run-attempt").Serve("jobs-page-1");

        await Api(Push).GetRunTimesAsync(Ct);

        Assert.Equal(2, _api.Headers.Count);
        Assert.All(_api.Headers, headers =>
        {
            Assert.Contains("Accept: application/vnd.github+json", headers, StringComparison.Ordinal);
            Assert.Contains("X-GitHub-Api-Version: 2022-11-28", headers, StringComparison.Ordinal);
            Assert.Contains("Authorization: Bearer " + Token, headers, StringComparison.Ordinal);
            Assert.Contains("User-Agent: xping/", headers, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("https://ghes.example/api/v3")]
    [InlineData("https://ghes.example/api/v3/")]
    public async Task OnlyTheApiUrlIsCalled(string root)
    {
        _api.Serve("repository", "GET /api/v3" + Repo);

        await Api(Push with { ApiUrl = new Uri(root) }).GetDefaultBranchAsync(Ct);

        Assert.Equal(["GET https://ghes.example/api/v3" + Repo], _api.Requests);
    }

    [Fact]
    public async Task ARedirectIsAFailure()
    {
        _api.On("GET " + Repo, 302, "{}", ("Location", "https://elsewhere.example/"));

        ApiLookup<string> lookup = await Api(Push).GetDefaultBranchAsync(Ct);

        Assert.Equal(new LookupGap("DefaultBranch", 302, "unexpected redirect", null), Assert.Single(lookup.Gaps));
        Assert.Single(_api.Requests);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(429)]
    public async Task OneRetryOn5xxAndRateLimits(int status)
    {
        _api.InTurn("GET " + Repo, (status, "{}"), (200, """{"default_branch":"main"}"""));

        Task<ApiLookup<string>> lookup = Api(Push).GetDefaultBranchAsync(Ct);
        Assert.Single(_api.Requests);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("main", (await lookup).Value);
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task ASecondFailureIsFinal()
    {
        _api.On("GET " + Repo, 503);

        Task<ApiLookup<string>> lookup = Api(Push).GetDefaultBranchAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(new LookupGap("DefaultBranch", 503, "the provider didn't answer", null), Assert.Single((await lookup).Gaps));
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task AnUnreachableProviderIsAFailure()
    {
        _api.On("GET " + Repo, _ => Task.FromException<HttpResponseMessage>(new HttpRequestException("no route")));

        Task<ApiLookup<string>> lookup = Api(Push).GetDefaultBranchAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("the provider didn't answer", Assert.Single((await lookup).Gaps).Reason);
    }

    [Fact]
    public async Task ARateLimitIsWaitedOutUntilItsReset()
    {
        // The recorded reset, 8 s away.
        _time.SetUtcNow(DateTimeOffset.FromUnixTimeSeconds(ResetOf("rate-limited") - 8));
        _api.Serve("rate-limited");

        Task<ApiLookup<string>> lookup = Api(Push).GetDefaultBranchAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(7));
        Assert.Single(_api.Requests);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(new LookupGap("DefaultBranch", 403, "rate limited", null), Assert.Single((await lookup).Gaps));
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task ALongRetryAfterIsNotWaited()
    {
        _api.On("GET " + Repo, 429, "{}", ("Retry-After", "11"));

        ApiLookup<string> lookup = await Api(Push).GetDefaultBranchAsync(Ct);

        Assert.Equal(new LookupGap("DefaultBranch", 429, "rate limited", null), Assert.Single(lookup.Gaps));
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task WithoutATokenNothingIsCalled()
    {
        var api = new GitHubProviderApi(ForkRelay, null, _http, _time);

        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetRunTimesAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetDefaultBranchAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetPullRequestTextAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetPullRequestOfRunAsync(Ct)).Status);
        Assert.Empty(_api.Requests);
    }

    [Theory]
    [InlineData("acme")]
    [InlineData("acme/shop/api")]
    [InlineData("acme/..")]
    [InlineData("../shop")]
    [InlineData("acme/")]
    [InlineData(null)]
    public async Task AnOddRepositoryNameCallsNothing(string? repository)
    {
        ApiLookup<string> lookup = await Api(Push with { Repository = repository }).GetDefaultBranchAsync(Ct);

        Assert.Equal("repository name has an unexpected shape", Assert.Single(lookup.Gaps).Reason);
        Assert.Empty(_api.Requests);
    }

    [Fact]
    public async Task AnOversizedResponseIsAFailure()
    {
        _api.On("GET " + Repo, 200, "\"" + new string('a', GitHubProviderApi.MaxResponseBytes) + "\"");

        ApiLookup<string> lookup = await Api(Push).GetDefaultBranchAsync(Ct);

        Assert.Equal("response too large", Assert.Single(lookup.Gaps).Reason);
        Assert.Single(_api.Requests);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"default_branch":"\ud800"}""")]
    public async Task AnUnexpectedBodyIsAFailure(string body)
    {
        _api.On("GET " + Repo, 200, body);

        Assert.Equal("unexpected response", Assert.Single((await Api(Push).GetDefaultBranchAsync(Ct)).Gaps).Reason);
    }

    [Fact]
    public async Task LookupsStopAtTheDeadline()
    {
        _api.On(Run, NeverAsync);
        GitHubProviderApi api = Api(Push);

        Task<ApiLookup<RunTimes>> times = api.GetRunTimesAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.False(times.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));

        ApiLookup<RunTimes> lookup = await times;
        Assert.Equal(ApiLookupStatus.Failed, lookup.Status);
        Assert.Equal(["RunStartedAt", "JobStartedAt"], lookup.Gaps.Select(gap => gap.Field));
        Assert.All(lookup.Gaps, gap => Assert.Equal("lookup time limit", gap.Reason));
        Assert.Equal("lookup time limit", Assert.Single((await api.GetDefaultBranchAsync(Ct)).Gaps).Reason);
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task TheDeadlineKeepsWhatWasFound()
    {
        _api.Serve("run-attempt").On(Jobs + "1", NeverAsync);

        Task<ApiLookup<RunTimes>> times = Api(Push).GetRunTimesAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(30));

        ApiLookup<RunTimes> lookup = await times;
        Assert.Equal(new RunTimes(RunStart, null), lookup.Value);
        Assert.Equal(new LookupGap("JobStartedAt", null, "lookup time limit", null), Assert.Single(lookup.Gaps));
    }

    [Fact]
    public async Task TheCallersCancellationPropagates()
    {
        _api.On(Run, NeverAsync);
        using var caller = new CancellationTokenSource();

        Task<ApiLookup<RunTimes>> lookup = Api(Push).GetRunTimesAsync(caller.Token);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);
    }

    [Fact]
    public async Task TheTokenIsNeverInADiagnostic()
    {
        string echo = JsonSerializer.Serialize(new { message = "bad token " + Token });
        ProviderContext context = ForkRelay with { RunId = "48536118121", DefaultBranch = null };
        _api.On(Run, 401, echo).On(Jobs + "1", 401, echo).On("GET " + Repo, 403, echo).On(CommitPulls, 403, echo);

        (_, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(
            context, ContextNeeds.JobTimes | ContextNeeds.DefaultBranch | ContextNeeds.PullRequestOfRun, Api(context), Ct);

        Assert.Equal(4, diagnostics.Count);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(DiagnosticCodes.ProviderLookupFailed, diagnostic.Code);
            Assert.DoesNotContain(Token, diagnostic.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("bad token", diagnostic.Message, StringComparison.Ordinal);
        });
    }

    // ---- Helpers ----

    private GitHubProviderApi Api(ProviderContext context) => new(context, new VcsCredential(Token), _http, _time);

    private async Task FindsNoneAsync(Action<JsonNode> change)
    {
        string pulls = OpenList(change);
        _api.On(CommitPulls, 200, pulls).On(OpenPulls + "1", 200, pulls);

        ApiLookup<PullRequestRef> lookup = await Api(ForkRelay).GetPullRequestOfRunAsync(Ct);

        Assert.Null(lookup.Value);
        Assert.Equal(new LookupGap("PullRequest", null, "no open pull request has this head", null), Assert.Single(lookup.Gaps));
    }

    private static string OpenList(Action<JsonNode> change)
    {
        JsonArray pulls = RecordedApi.Body("pulls-open").AsArray();
        change(ForkPull(pulls));
        return pulls.ToJsonString();
    }

    private static JsonNode ForkPull(JsonArray pulls) => pulls.Single(pull => pull!["number"]!.GetValue<int>() == 3)!;

    // A page of queued jobs, then one running job per given runner.
    private static string JobsPage(int others, params string[] runners) => JsonSerializer.Serialize(new
    {
        jobs = Enumerable.Repeat(new { status = "completed", runner_name = Runner, started_at = "2026-12-10T11:00:00Z" }, others)
            .Concat(runners.Select(runner => new { status = "in_progress", runner_name = runner, started_at = "2026-12-10T11:30:49Z" })),
    });

    private static long ResetOf(string name)
    {
        string file = File.ReadAllText(Testing.RepositoryPaths.Combine("samples", "providers", "github", "api", name + ".json"));
        return long.Parse(JsonNode.Parse(file)!["headers"]!["x-ratelimit-reset"]!.GetValue<string>(), CultureInfo.InvariantCulture);
    }

    private static async Task<HttpResponseMessage> NeverAsync(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        throw new InvalidOperationException("Unreachable.");
    }

    [GeneratedRegex(@"^GET https://api\.github\.com/repos/xping-fixtures/context-fixtures/(?:commits/[0-9a-f]{40}/pulls\?per_page=100|pulls\?state=open&sort=updated&direction=desc&per_page=100&page=[1-3])$", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedRequest();
}
