// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Providers.Comments;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.AzureDevOps.Tests.Api;

/// <summary>Azure DevOps' lookups against recorded responses (Spec 048 §4–§7, §12).</summary>
public sealed class AzureDevOpsProviderApiTests : IDisposable
{
    private const string Fixtures = "azure-devops";
    private const string Pat = "apersonalaccesstoken";
    private const string BuildToken = "eyJhbGciOiJub25lIn0.eyJzdWIiOiJidWlsZCJ9.c2lnbmF0dXJl";
    private const string Project = "/xping-fixtures/ContextFixtures";
    private const string Version = "?api-version=7.1";
    private const string Repo = "GET " + Project + "/_apis/git/repositories/context-fixtures" + Version;
    private const string Build = "GET " + Project + "/_apis/build/builds/23" + Version;
    private const string Timeline = "GET " + Project + "/_apis/build/builds/23/timeline" + Version;
    private const string JobId = "00000000-0000-0000-0000-000000000029";
    private const string ViewBuilds = "build service's \"View builds\"";
    private const string ReadRepository = "build service's repository \"Read\"";

    private static readonly DateTimeOffset BuildStart = new DateTimeOffset(2026, 12, 17, 12, 17, 9, TimeSpan.Zero).AddTicks(84339);
    private static readonly DateTimeOffset JobStart = new DateTimeOffset(2026, 12, 17, 12, 17, 11, TimeSpan.Zero).AddTicks(2033333);
    private static readonly DateTimeOffset FromEnv = new(2026, 12, 17, 12, 17, 5, TimeSpan.Zero);

    // The job that recorded timeline.json; its run start as if the variable were missing.
    private static readonly ProviderContext Run = new()
    {
        Provider = SessionCiProvider.AzureDevOps,
        Event = RunEvent.Push,
        ServerUrl = new Uri("https://dev.azure.com/xping-fixtures/"),
        ApiUrl = new Uri("https://dev.azure.com/xping-fixtures/"),
        Repository = "xping-fixtures/ContextFixtures/context-fixtures",
        RunProject = "ContextFixtures",
        RunId = "23",
        JobId = JobId,
        JobAttempt = "1",
        Tokens = new TokenPresence(Api: true, HistoryWriter: false),
    };

    private readonly RecordedApi _api = new(Fixtures);
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 18, 0, TimeSpan.Zero));
    private readonly HttpClient _http;

    public AzureDevOpsProviderApiTests() => _http = new HttpClient(_api) { Timeout = Timeout.InfiniteTimeSpan };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _http.Dispose();
        _api.Dispose();
    }

    // ---- Run times (§4) ----

    [Theory]
    [InlineData("timeline", "2026-12-17T12:17:11.2033333Z")]
    [InlineData("timeline-retry", "2026-12-17T12:17:54.31Z")]
    public async Task TheJobIsTheTimelineRecordWithThisJobId(string recorded, string started)
    {
        // The variables of the job that recorded the timeline while it ran.
        Dictionary<string, string> job = JobVariables(recorded);
        _api.Serve(recorded);

        ApiLookup<RunTimes> lookup = await Api(Run with
        {
            RunStartedAt = FromEnv,
            JobId = job["SYSTEM_JOBID"],
            JobAttempt = job["SYSTEM_JOBATTEMPT"],
        }).GetRunTimesAsync(Ct);

        Assert.Equal(ApiLookupStatus.Found, lookup.Status);
        Assert.Equal(DateTimeOffset.Parse(started, System.Globalization.CultureInfo.InvariantCulture), lookup.Value!.JobStartedAt);
    }

    [Fact]
    public async Task ARetriedJobTakesItsOwnAttempt()
    {
        // Attempt 1's id is gone from the timeline a retry sees: only the new record is in it.
        _api.Serve("timeline-retry");

        ApiLookup<RunTimes> lookup = await Api(Run with { RunStartedAt = FromEnv }).GetRunTimesAsync(Ct);

        Assert.Equal("job not found in the timeline", Assert.Single(lookup.Gaps).Reason);
    }

    [Theory]
    [InlineData("2", "the timeline record is another attempt")]
    [InlineData("first", "job attempt unknown")]
    [InlineData("0", "job attempt unknown")]
    public async Task AnotherAttemptsRecordIsNotTaken(string attempt, string reason)
    {
        _api.Serve("timeline");

        ApiLookup<RunTimes> lookup = await Api(Run with { RunStartedAt = FromEnv, JobAttempt = attempt }).GetRunTimesAsync(Ct);

        Assert.Equal(new RunTimes(FromEnv, null), lookup.Value);
        Assert.Equal(new LookupGap("JobStartedAt", null, reason, null), Assert.Single(lookup.Gaps));
    }

    [Fact]
    public async Task TheRunStartFromEnvMakesNoBuildCall()
    {
        _api.Serve("timeline");

        ApiLookup<RunTimes> lookup = await Api(Run with { RunStartedAt = FromEnv }).GetRunTimesAsync(Ct);

        Assert.Equal((ApiLookupStatus.Found, new RunTimes(FromEnv, JobStart)), (lookup.Status, lookup.Value));
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task WithoutTheVariableTheRunStartComesFromTheBuild()
    {
        _api.Serve("build").Serve("timeline");

        ApiLookup<RunTimes> lookup = await Api(Run).GetRunTimesAsync(Ct);

        Assert.Equal((ApiLookupStatus.Found, new RunTimes(BuildStart, JobStart)), (lookup.Status, lookup.Value));
        Assert.Empty(lookup.Gaps);
    }

    [Fact]
    public async Task AnUnknownJobIdMakesNoTimelineCall()
    {
        _api.Serve("build");

        ApiLookup<RunTimes> lookup = await Api(Run with { JobId = null }).GetRunTimesAsync(Ct);

        Assert.Equal((ApiLookupStatus.Partial, new RunTimes(BuildStart, null)), (lookup.Status, lookup.Value));
        Assert.Equal("job id unknown", Assert.Single(lookup.Gaps).Reason);
        Assert.Single(_api.Requests);
    }

    [Theory]
    [InlineData("type", "Phase")]
    [InlineData("id", "00000000-0000-0000-0000-000000000099")]
    public async Task AMissingRecordLeavesTheJobStartNull(string property, string value) =>
        await JobStartFailsAsync(records => JobRecord(records)[property] = value, "job not found in the timeline");

    [Fact]
    public async Task TwoRecordsWithThisIdLeaveTheJobStartNull() =>
        await JobStartFailsAsync(records => records.Add(JobRecord(records).DeepClone()), "several timeline records have this job id");

    [Fact]
    public async Task ARecordWithoutAStartTimeIsUnexpected() =>
        await JobStartFailsAsync(records => JobRecord(records)["startTime"] = null, "unexpected response");

    [Fact]
    public async Task AnUnparseableTimestampReadsAsNull() =>
        await JobStartFailsAsync(records => JobRecord(records)["startTime"] = "2026-12-17T12:17:11", "unexpected response");

    [Fact]
    public async Task AnAttemptThatIsNoNumberIsNotTaken() =>
        await JobStartFailsAsync(records => JobRecord(records)["attempt"] = "1", "the timeline record is another attempt");

    [Fact]
    public async Task TheJobIdMatchesInAnyCase()
    {
        const string id = "abcdefab-0000-0000-0000-000000000001";
        JsonNode timeline = RecordedApi.Body(Fixtures, "timeline");
        JobRecord(timeline["records"]!.AsArray())["id"] = id.ToUpperInvariant();
        _api.On(Timeline, 200, timeline.ToJsonString());

        Assert.Equal(JobStart, (await Api(Run with { RunStartedAt = FromEnv, JobId = id }).GetRunTimesAsync(Ct)).Value!.JobStartedAt);
    }

    [Fact]
    public async Task ACrossProjectPipelineReadsBuildsInItsOwnProject()
    {
        _api.Serve("build", "GET /xping-fixtures/Ops%20Fixtures/_apis/build/builds/23" + Version)
            .Serve("timeline", "GET /xping-fixtures/Ops%20Fixtures/_apis/build/builds/23/timeline" + Version);

        ApiLookup<RunTimes> lookup = await Api(Run with { RunProject = "Ops Fixtures" }).GetRunTimesAsync(Ct);

        Assert.Equal(new RunTimes(BuildStart, JobStart), lookup.Value);
    }

    [Fact]
    public async Task AForbiddenTimelineNamesViewBuilds()
    {
        // Without "View builds" Azure DevOps answers 404, not 403.
        _api.Serve("timeline-forbidden", Timeline);

        ApiLookup<RunTimes> lookup = await Api(Run with { RunStartedAt = FromEnv }).GetRunTimesAsync(Ct);

        Assert.Equal(new LookupGap("JobStartedAt", 404, "not found", ViewBuilds), Assert.Single(lookup.Gaps));
    }

    [Fact]
    public async Task AFailedTimelineKeepsTheRunStart()
    {
        _api.Serve("build").On(Timeline, 403);

        ApiLookup<RunTimes> lookup = await Api(Run).GetRunTimesAsync(Ct);

        Assert.Equal((ApiLookupStatus.Partial, new RunTimes(BuildStart, null)), (lookup.Status, lookup.Value));
        Assert.Equal(new LookupGap("JobStartedAt", 403, "forbidden", ViewBuilds), Assert.Single(lookup.Gaps));
    }

    [Fact]
    public async Task AFailedBuildCallStillReadsTheJobStart()
    {
        _api.On(Build, 403).Serve("timeline");

        ApiLookup<RunTimes> lookup = await Api(Run).GetRunTimesAsync(Ct);

        Assert.Equal((ApiLookupStatus.Partial, new RunTimes(null, JobStart)), (lookup.Status, lookup.Value));
        Assert.Equal(new LookupGap("RunStartedAt", 403, "forbidden", ViewBuilds), Assert.Single(lookup.Gaps));
    }

    [Theory]
    [InlineData(null, "ContextFixtures", "run id unknown")]
    [InlineData("../../secrets", "ContextFixtures", "run id unknown")]
    [InlineData("23", null, "pipeline project unknown")]
    [InlineData("23", "..", "pipeline project unknown")]
    public async Task AnUnknownRunCallsNothing(string? runId, string? project, string reason)
    {
        ApiLookup<RunTimes> lookup = await Api(Run with { RunId = runId, RunProject = project }).GetRunTimesAsync(Ct);

        Assert.Empty(_api.Requests);
        Assert.Equal(ApiLookupStatus.Failed, lookup.Status);
        Assert.Equal(["RunStartedAt", "JobStartedAt"], lookup.Gaps.Select(gap => gap.Field));
        Assert.All(lookup.Gaps, gap => Assert.Equal(reason, gap.Reason));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("org/project")]
    public async Task TheJobStartNeedsNoRepositoryName(string? repository)
    {
        _api.Serve("timeline");

        ApiLookup<RunTimes> lookup = await Api(Run with { RunStartedAt = FromEnv, Repository = repository }).GetRunTimesAsync(Ct);

        Assert.Equal((ApiLookupStatus.Found, new RunTimes(FromEnv, JobStart)), (lookup.Status, lookup.Value));
    }

    [Fact]
    public async Task WithoutTheApiUrlNothingIsCalled()
    {
        ApiLookup<RunTimes> lookup = await Api(Run with { ApiUrl = null }).GetRunTimesAsync(Ct);

        Assert.All(lookup.Gaps, gap => Assert.Equal("API URL unknown", gap.Reason));
        Assert.Empty(_api.Requests);
    }

    // ---- Default branch and PR text (§5) ----

    [Fact]
    public async Task TheDefaultBranchComesFromTheRepository()
    {
        _api.Serve("repository");

        ApiLookup<string> lookup = await Api(Run).GetDefaultBranchAsync(Ct);

        Assert.Equal((ApiLookupStatus.Found, "main"), (lookup.Status, lookup.Value));
    }

    [Fact]
    public async Task AnEmptyRepositoryHasNoDefaultBranch()
    {
        _api.Serve("repository-empty");

        ApiLookup<string> lookup = await Api(Run with { Repository = "xping-fixtures/ContextFixtures/empty" }).GetDefaultBranchAsync(Ct);

        Assert.Equal((ApiLookupStatus.NotFound, null), (lookup.Status, lookup.Value));
        Assert.Equal(new LookupGap("DefaultBranch", null, "the repository has no default branch", null), Assert.Single(lookup.Gaps));
    }

    [Theory]
    [InlineData("""{"id":"1","defaultBranch":"refs/tags/v1"}""")]
    [InlineData("""{"id":"1","defaultBranch":""}""")]
    [InlineData("""{"id":"1","defaultBranch":null}""")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("not json")]
    public async Task AnUnexpectedRepositoryIsAFailure(string body)
    {
        _api.On(Repo, 200, body);

        ApiLookup<string> lookup = await Api(Run).GetDefaultBranchAsync(Ct);

        Assert.Equal((ApiLookupStatus.Failed, null), (lookup.Status, lookup.Value));
        Assert.Equal("unexpected response", Assert.Single(lookup.Gaps).Reason);
    }

    [Theory]
    [InlineData("pull-request", 2, "Add the login page", "Adds the login page. Nothing else.")]
    [InlineData("pull-request-no-description", 3, "Change the README from a fork", null)]
    public async Task PullRequestTextComesFromThePullRequest(string recorded, int number, string title, string? description)
    {
        _api.Serve(recorded);

        ApiLookup<PullRequestDetails> lookup =
            await Api(Run with { PullRequest = new PullRequestRef { Number = number } }).GetPullRequestTextAsync(Ct);

        Assert.Equal((ApiLookupStatus.Found, new PullRequestDetails(title, description)), (lookup.Status, lookup.Value));
    }

    [Fact]
    public async Task NoDescriptionIsAnEmptyDescription()
    {
        ProviderContext pr = Run with { PullRequest = new PullRequestRef { Number = 3 } };
        _api.Serve("pull-request-no-description");

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) =
            await ProviderContextLookups.CompleteAsync(pr, ContextNeeds.PullRequestText, Api(pr), Ct);

        Assert.Empty(diagnostics);
        Assert.Null(completed.PullRequest!.Description);
    }

    [Fact]
    public async Task ThePullRequestOfARunIsNotSupported()
    {
        ApiLookup<PullRequestRef> lookup = await Api(Run).GetPullRequestOfRunAsync(Ct);

        Assert.Equal(ApiLookupStatus.NotSupported, lookup.Status);
        Assert.Empty(lookup.Gaps);
        Assert.Empty(_api.Requests);
    }

    // ---- Requests (§7) ----

    [Fact]
    public async Task ABuildTokenIsSentAsBearer()
    {
        _api.Serve("repository");

        await Api(Run, BuildToken).GetDefaultBranchAsync(Ct);

        Assert.Contains("Authorization: Bearer " + BuildToken, Assert.Single(_api.Headers), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APatIsSentAsBasicWithAnEmptyUser()
    {
        _api.Serve("repository");

        await Api(Run).GetDefaultBranchAsync(Ct);

        string basic = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(":" + Pat));
        Assert.Contains("Authorization: Basic " + basic, Assert.Single(_api.Headers), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryRequestCarriesTheApiVersionAndUserAgent()
    {
        ProviderContext pr = Run with { PullRequest = new PullRequestRef { Number = 2 } };
        _api.Serve("build").Serve("timeline").Serve("repository").Serve("pull-request");
        AzureDevOpsProviderApi api = Api(pr);

        await api.GetRunTimesAsync(Ct);
        await api.GetDefaultBranchAsync(Ct);
        await api.GetPullRequestTextAsync(Ct);

        Assert.Equal(4, _api.Requests.Count);
        Assert.All(_api.Requests, request => Assert.EndsWith(Version, request, StringComparison.Ordinal));
        Assert.All(_api.Headers, headers =>
        {
            Assert.Contains("User-Agent: xping/", headers, StringComparison.Ordinal);
            Assert.Contains("Accept: application/json", headers, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("https://dev.azure.com/acme/", "https://dev.azure.com/acme")]
    [InlineData("https://acme.visualstudio.com", "https://acme.visualstudio.com")]
    [InlineData("https://tfs.example.com:8080/tfs/Default%20Collection/", "https://tfs.example.com:8080/tfs/Default%20Collection")]
    public async Task OnlyTheCollectionUriIsCalled(string collection, string root)
    {
        const string path = "/Sklep%20%C5%9Aw/_apis/git/repositories/caf%C3%A9%20%26%20co" + Version;
        _api.Serve("repository", "GET " + new Uri(root + path).PathAndQuery);

        await Api(Run with { ApiUrl = new Uri(collection), Repository = "acme/Sklep Św/café & co" }).GetDefaultBranchAsync(Ct);

        Assert.Equal(["GET " + root + path], _api.Requests);
    }

    [Theory]
    [InlineData(203, "application/json")]
    [InlineData(200, "text/html; charset=utf-8")]
    public async Task ASignInPageIsARefusedToken(int status, string contentType)
    {
        _api.On(Repo, status, "<html></html>", ("Content-Type", contentType));

        ApiLookup<string> lookup = await Api(Run).GetDefaultBranchAsync(Ct);

        Assert.Equal(new LookupGap("DefaultBranch", status, "the token was refused", ReadRepository), Assert.Single(lookup.Gaps));
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task TheSignInPageIsARefusedToken()
    {
        _api.Serve("unauthenticated");

        Assert.Equal("the token was refused", Assert.Single((await Api(Run).GetDefaultBranchAsync(Ct)).Gaps).Reason);
    }

    [Fact]
    public async Task ARedirectIsAFailure()
    {
        // What a missing or wrong token really gets.
        _api.Serve("sign-in-redirect");

        ApiLookup<string> lookup = await Api(Run).GetDefaultBranchAsync(Ct);

        Assert.Equal(new LookupGap("DefaultBranch", 302, "unexpected redirect", ReadRepository), Assert.Single(lookup.Gaps));
        Assert.Single(_api.Requests);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task OneRetryOn429And5xx(int status)
    {
        _api.InTurn(Repo, (status, "{}"), (200, RecordedApi.Body(Fixtures, "repository").ToJsonString()));

        Task<ApiLookup<string>> lookup = Api(Run).GetDefaultBranchAsync(Ct);
        Assert.Single(_api.Requests);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("main", (await lookup).Value);
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task ARateLimitIsWaitedOutForItsRetryAfter()
    {
        _api.Serve("rate-limited");

        Task<ApiLookup<string>> lookup = Api(Run).GetDefaultBranchAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(4));
        Assert.Single(_api.Requests);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(new LookupGap("DefaultBranch", 429, "rate limited", null), Assert.Single((await lookup).Gaps));
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task ALongRetryAfterIsNotWaited()
    {
        _api.On(Repo, 429, "{}", ("Retry-After", "11"));

        Assert.Equal("rate limited", Assert.Single((await Api(Run).GetDefaultBranchAsync(Ct)).Gaps).Reason);
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task WithoutATokenNothingIsCalled()
    {
        var api = new AzureDevOpsProviderApi(Run with { PullRequest = new PullRequestRef { Number = 2 } }, null, _http, _time);

        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetRunTimesAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetDefaultBranchAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NoToken, (await api.GetPullRequestTextAsync(Ct)).Status);
        Assert.Empty(_api.Requests);
    }

    [Theory]
    [InlineData("org/project")]
    [InlineData("org/project/repo/more")]
    [InlineData("org/../repo")]
    [InlineData("org/project/..")]
    [InlineData("org//repo")]
    [InlineData(null)]
    public async Task AnOddRepositoryNameCallsNothing(string? repository)
    {
        ApiLookup<string> lookup = await Api(Run with { Repository = repository }).GetDefaultBranchAsync(Ct);

        Assert.Equal("repository name has an unexpected shape", Assert.Single(lookup.Gaps).Reason);
        Assert.Empty(_api.Requests);
    }

    [Fact]
    public async Task AnOversizedResponseIsAFailure()
    {
        _api.On(Repo, 200, "\"" + new string('a', LookupRequests.MaxResponseBytes) + "\"");

        Assert.Equal("response too large", Assert.Single((await Api(Run).GetDefaultBranchAsync(Ct)).Gaps).Reason);
    }

    [Fact]
    public async Task LookupsStopAtTheDeadline()
    {
        _api.Serve("build").On(Timeline, NeverAsync);
        AzureDevOpsProviderApi api = Api(Run);

        Task<ApiLookup<RunTimes>> times = api.GetRunTimesAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.False(times.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));

        ApiLookup<RunTimes> lookup = await times;
        Assert.Equal(new RunTimes(BuildStart, null), lookup.Value);
        Assert.Equal("lookup time limit", Assert.Single(lookup.Gaps).Reason);
        Assert.Equal("lookup time limit", Assert.Single((await api.GetDefaultBranchAsync(Ct)).Gaps).Reason);
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task TheCallersCancellationPropagates()
    {
        _api.On(Build, NeverAsync);
        using var caller = new CancellationTokenSource();

        Task<ApiLookup<RunTimes>> lookup = Api(Run).GetRunTimesAsync(caller.Token);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);
    }

    [Fact]
    public async Task TheTokenIsNeverInADiagnostic()
    {
        string echo = JsonSerializer.Serialize(new { message = "bad token " + Pat });
        ProviderContext pr = Run with { PullRequest = new PullRequestRef { Number = 2 } };
        _api.On(Build, 401, echo).On(Timeline, 403, echo).On(Repo, 404, echo)
            .On("GET " + Project + "/_apis/git/repositories/context-fixtures/pullrequests/2" + Version, 400, echo);

        (_, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(
            pr, ContextNeeds.JobTimes | ContextNeeds.DefaultBranch | ContextNeeds.PullRequestText, Api(pr), Ct);

        Assert.Equal(5, diagnostics.Count);
        Assert.Equal(
            $"The provider API lookup of JobStartedAt failed (HTTP 403): forbidden; it needs the {ViewBuilds} permission.",
            diagnostics[1].Message);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(DiagnosticCodes.ProviderLookupFailed, diagnostic.Code);
            Assert.DoesNotContain(Pat, diagnostic.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("bad token", diagnostic.Message, StringComparison.Ordinal);
        });
    }

    // ---- Helpers ----

    private AzureDevOpsProviderApi Api(ProviderContext context, string token = Pat) => new(context, new VcsCredential(token), _http, _time);

    private async Task JobStartFailsAsync(Action<JsonArray> change, string reason)
    {
        JsonNode timeline = RecordedApi.Body(Fixtures, "timeline");
        change(timeline["records"]!.AsArray());
        _api.On(Timeline, 200, timeline.ToJsonString());

        ApiLookup<RunTimes> lookup = await Api(Run with { RunStartedAt = FromEnv }).GetRunTimesAsync(Ct);

        Assert.Equal((ApiLookupStatus.Partial, new RunTimes(FromEnv, null)), (lookup.Status, lookup.Value));
        Assert.Equal(new LookupGap("JobStartedAt", null, reason, null), Assert.Single(lookup.Gaps));
    }

    private static JsonNode JobRecord(JsonArray records) => records.Single(record => record!["type"]!.GetValue<string>() == "Job")!;

    private static Dictionary<string, string> JobVariables(string recorded) =>
        File.ReadLines(Testing.RepositoryPaths.Combine("samples", "providers", Fixtures, "api", recorded + ".job.env"))
            .Select(line => line.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);

    private static async Task<HttpResponseMessage> NeverAsync(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        throw new InvalidOperationException("Unreachable.");
    }
}
