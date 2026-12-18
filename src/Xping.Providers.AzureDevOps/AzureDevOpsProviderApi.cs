// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using Xping.Providers.Comments;

using static Xping.Providers.LookupRequests;

namespace Xping.Providers.AzureDevOps;

/// <summary>
/// The lookups Azure Pipelines' environment can't answer (Spec 048 §4–§7). Every request is a
/// <c>GET</c> under <see cref="ProviderContext.ApiUrl"/>, and only project and repository names and
/// ids enter a URL, never a value a pull request's author writes. A lookup that can't be sure returns
/// nothing.
/// </summary>
internal sealed class AzureDevOpsProviderApi(ProviderContext context, VcsCredential? token, HttpClient http, TimeProvider time) : IProviderApi
{
    // Read as "it needs the … permission" (XPD021).
    private const string ViewBuilds = "build service's \"View builds\"";
    private const string ReadRepository = "build service's repository \"Read\"";

    private readonly LookupRequests _requests = new(
        http,
        time,
        uri => AzureDevOpsApi.Request(HttpMethod.Get, uri, token!.Token),
        (response, operation, _, _) => Task.FromResult(AzureDevOpsApi.SignInPage(response, operation)));

    private readonly VcsRepositoryRef? _repository = RepositoryOf(context);

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public Task<ApiLookup<RunTimes>> GetRunTimesAsync(CancellationToken ct)
    {
        const string run = nameof(ProviderContext.RunStartedAt);
        const string job = nameof(ProviderContext.JobStartedAt);
        string[] fields = context.RunStartedAt is null ? [run, job] : [job];

        // Builds need the collection, the pipeline's project and the run, never the repository.
        return LookupAsync<RunTimes>(fields, repository: false, async () =>
        {
            if (context.ApiUrl is null)
                return Failed<RunTimes>(fields, "API URL unknown");
            if (RunId() is not { } runId)
                return Failed<RunTimes>(fields, "run id unknown");
            if (context.RunProject is not { } project || !IsSegment(project))
                return Failed<RunTimes>(fields, "pipeline project unknown");

            // The pipeline's project, which may not be the repository's (§9).
            string build = $"{Uri.EscapeDataString(project)}/_apis/build/builds/{runId}";
            (DateTimeOffset? runStarted, Failure? runFailure) = context.RunStartedAt is { } known
                ? (known, null)
                : await RunStartAsync(build, ct).ConfigureAwait(false);
            (DateTimeOffset? jobStarted, Failure? jobFailure) = await JobStartAsync(build, ct).ConfigureAwait(false);

            List<LookupGap> gaps = [];
            if (runFailure is not null)
                gaps.Add(Gap(run, runFailure, ViewBuilds));
            if (jobFailure is not null)
                gaps.Add(Gap(job, jobFailure, ViewBuilds));

            ApiLookupStatus status = gaps.Count switch
            {
                0 => ApiLookupStatus.Found,
                1 => ApiLookupStatus.Partial,
                _ => ApiLookupStatus.Failed,
            };
            return new ApiLookup<RunTimes>(gaps.Count == 2 ? null : new RunTimes(runStarted, jobStarted), status, gaps);
        });
    }

    /// <inheritdoc />
    public Task<ApiLookup<string>> GetDefaultBranchAsync(CancellationToken ct)
    {
        const string field = nameof(ProviderContext.DefaultBranch);

        return LookupAsync<string>([field], repository: true, async () =>
        {
            (Repository? repository, Failure? failure) = await _requests.GetAsync(Address(string.Empty), ReadRepositoryJson, ct).ConfigureAwait(false);
            if (failure is not null)
                return new ApiLookup<string>(null, ApiLookupStatus.Failed, [Gap(field, failure, ReadRepository)]);

            return repository!.DefaultBranch is { } branch
                ? new ApiLookup<string>(branch, ApiLookupStatus.Found, [])
                : new ApiLookup<string>(null, ApiLookupStatus.NotFound, [new LookupGap(field, null, "the repository has no default branch", null)]);
        });
    }

    /// <inheritdoc />
    public Task<ApiLookup<PullRequestDetails>> GetPullRequestTextAsync(CancellationToken ct)
    {
        const string title = nameof(ProviderContext.PullRequest) + "." + nameof(PullRequestRef.Title);
        const string description = nameof(ProviderContext.PullRequest) + "." + nameof(PullRequestRef.Description);

        return LookupAsync<PullRequestDetails>([title, description], repository: true, async () =>
        {
            if (context.PullRequest?.Number is not { } number)
                return Failed<PullRequestDetails>([title, description], "pull request number unknown");

            (PullRequestDetails? details, Failure? failure) = await _requests.GetAsync(
                Address(string.Create(CultureInfo.InvariantCulture, $"/pullrequests/{number}")),
                json => json.Text("title") is { Length: > 0 } text ? new PullRequestDetails(text, json.Text("description")) : null,
                ct).ConfigureAwait(false);

            // A pull request without a description has no such property: empty, so no gap (§5.2).
            return failure is null
                ? new ApiLookup<PullRequestDetails>(details, ApiLookupStatus.Found, [])
                : new ApiLookup<PullRequestDetails>(
                    null,
                    ApiLookupStatus.Failed,
                    [Gap(title, failure, ReadRepository), Gap(description, failure, ReadRepository)]);
        });
    }

    /// <inheritdoc />
    /// <remarks>Azure DevOps has no <c>workflow_run</c> (§6).</remarks>
    public Task<ApiLookup<PullRequestRef>> GetPullRequestOfRunAsync(CancellationToken ct) =>
        Task.FromResult(new ApiLookup<PullRequestRef>(null, ApiLookupStatus.NotSupported, []));

    // ---- The calls ----

    private async Task<(DateTimeOffset? Value, Failure? Failure)> RunStartAsync(string build, CancellationToken ct)
    {
        (string? started, Failure? failure) =
            await _requests.GetAsync(CollectionAddress(build), json => json.Text("startTime"), ct).ConfigureAwait(false);
        return failure is null ? Time(started) : (null, failure);
    }

    // SYSTEM_JOBID is the id of this job's timeline record (§4.1).
    private async Task<(DateTimeOffset? Value, Failure? Failure)> JobStartAsync(string build, CancellationToken ct)
    {
        if (context.JobId is not { } jobId)
            return (null, Reason("job id unknown"));
        if (ProviderEnvironment.PositiveNumber(context.JobAttempt) is not { } attempt)
            return (null, Reason("job attempt unknown"));

        (List<JobRecord>? jobs, Failure? failure) =
            await _requests.GetAsync(CollectionAddress(build + "/timeline"), json => Jobs(json, jobId), ct).ConfigureAwait(false);
        if (failure is not null)
            return (null, failure);

        return jobs switch
        {
            [] => (null, Reason("job not found in the timeline")),
            [var job] => job.Attempt == attempt ? Time(job.StartTime) : (null, Reason("the timeline record is another attempt")),
            _ => (null, Reason("several timeline records have this job id")),
        };
    }

    // ---- The responses ----

    private static List<JobRecord>? Jobs(JsonElement json, string jobId)
    {
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("records", out JsonElement records) || records.ValueKind != JsonValueKind.Array)
            return null;

        return
        [
            .. records.EnumerateArray()
                .Where(record => string.Equals(record.Text("type"), "Job", StringComparison.Ordinal)
                    && string.Equals(record.Text("id"), jobId, StringComparison.OrdinalIgnoreCase))
                .Select(record => new JobRecord(
                    record.TryGetProperty("attempt", out JsonElement attempt) && attempt.ValueKind == JsonValueKind.Number && attempt.TryGetInt32(out int number)
                        ? number
                        : null,
                    record.Text("startTime"))),
        ];
    }

    // A repository without commits has no defaultBranch; any other unusable value is an unexpected response.
    private static Repository? ReadRepositoryJson(JsonElement json)
    {
        if (json.Text("id") is null)
            return null;
        if (!json.TryGetProperty("defaultBranch", out _))
            return new Repository(null);

        return BranchName(json.Text("defaultBranch")) is { } branch ? new Repository(branch) : null;
    }

    // ---- The preconditions ----

    private async Task<ApiLookup<T>> LookupAsync<T>(string[] fields, bool repository, Func<Task<ApiLookup<T>>> lookup)
    {
        // Spec 008 §5's capability already says there is no token.
        if (token is null)
            return new ApiLookup<T>(default, ApiLookupStatus.NoToken, []);
        if (repository && _repository is null)
            return Failed<T>(fields, "repository name has an unexpected shape");

        _requests.Start();
        return await lookup().ConfigureAwait(false);
    }

    // ---- The addresses ----

    private Uri Address(string suffix) => CollectionAddress(
        $"{Uri.EscapeDataString(_repository!.Owner)}/_apis/git/repositories/{Uri.EscapeDataString(_repository.Name)}{suffix}");

    // Spec 035 §10's join: trailing "/" trimmed, one added.
    private Uri CollectionAddress(string path) =>
        new(context.ApiUrl!.AbsoluteUri.TrimEnd('/') + "/" + path + "?" + AzureDevOpsApi.ApiVersion);

    private string? RunId() =>
        context.RunId is { Length: > 0 and <= 20 } runId && runId.All(char.IsAsciiDigit) ? runId : null;

    private static VcsRepositoryRef? RepositoryOf(ProviderContext context) =>
        VcsRepositoryRef.For(context) is { } repository && IsSegment(repository.Owner) && IsSegment(repository.Name)
            ? repository
            : null;

    // "." and ".." would be resolved away from the address.
    private static bool IsSegment(string value) => value is not ("" or "." or "..");

    // Every address is made of ids and names the agent sets, so a 404 means the token may not see the
    // thing: Azure DevOps answers that way without "View builds" (§4.2). So does the redirect to the
    // sign-in page with a wrong token (§7).
    private static LookupGap Gap(string field, Failure failure, string permission)
    {
        bool refused = failure.Kind is VcsFailureKind.Unauthorized or VcsFailureKind.Forbidden or VcsFailureKind.NotFound
            || failure.Status is >= 300 and < 400;
        return new LookupGap(field, failure.Status, failure.Reason, refused ? permission : null);
    }

    private sealed record JobRecord(int? Attempt, string? StartTime);

    private sealed record Repository(string? DefaultBranch);
}
