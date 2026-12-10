// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using Xping.Providers.Comments;

namespace Xping.Providers.GitHub;

/// <summary>
/// The four lookups GitHub's environment and event file can't answer (Spec 047 §4–§7). Every request
/// is a <c>GET</c> under <see cref="ProviderContext.ApiUrl"/>, and only the repository, ids and SHAs
/// enter a URL: branch names and head repositories come from a pull request's author (Spec 008 §4.4)
/// and are only compared with the response. A lookup that can't be sure returns nothing.
/// </summary>
internal sealed class GitHubProviderApi(ProviderContext context, VcsCredential? token, HttpClient http, TimeProvider time) : IProviderApi
{
    /// <summary>The time all lookups of one instance get, from the first one's start (§7).</summary>
    internal static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    /// <summary>The largest response body read (§7).</summary>
    internal const int MaxResponseBytes = 8 * 1024 * 1024;

    private const int PageSize = 100;
    private const int MaxJobPages = 10;
    private const int MaxPullPages = 3;

    private const string ActionsRead = "actions: read";
    private const string PullRequestsRead = "pull-requests: read";

    private static readonly TimeSpan BodyTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultRetryWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(10);

    private static readonly Failure UnexpectedResponse = new(VcsFailureKind.Unexpected, null, "unexpected response");
    private static readonly Failure TimeLimit = new(VcsFailureKind.Transient, null, "lookup time limit");

    private readonly VcsRepositoryRef? _repository = RepositoryOf(context);

    // Also the pull request GetPullRequestOfRunAsync found, so that one can have its text read.
    private int? _pullRequest = context.PullRequest?.Number;
    private long? _started;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public Task<ApiLookup<RunTimes>> GetRunTimesAsync(CancellationToken ct)
    {
        const string run = nameof(ProviderContext.RunStartedAt);
        const string job = nameof(ProviderContext.JobStartedAt);

        return LookupAsync<RunTimes>([run, job], async () =>
        {
            if (RunId() is not { } runId || context.RunAttempt is not { } attempt || attempt <= 0)
                return Failed<RunTimes>([run, job], "run id or attempt unknown");

            string path = string.Create(CultureInfo.InvariantCulture, $"actions/runs/{runId}/attempts/{attempt}");
            (DateTimeOffset? runStarted, Failure? runFailure) = await RunStartAsync(path, ct).ConfigureAwait(false);
            (DateTimeOffset? jobStarted, Failure? jobFailure) = await JobStartAsync(path, ct).ConfigureAwait(false);

            List<LookupGap> gaps = [];
            if (runFailure is not null)
                gaps.Add(Gap(run, runFailure, ActionsRead));
            if (jobFailure is not null)
                gaps.Add(Gap(job, jobFailure, ActionsRead));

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

        return LookupAsync<string>([field], async () =>
        {
            (string? branch, Failure? failure) = await GetAsync(string.Empty, json => BranchName(json.Text("default_branch")), ct).ConfigureAwait(false);

            // No permission to name: every job token can read its own repository (§5.1).
            return failure is null
                ? new ApiLookup<string>(branch, ApiLookupStatus.Found, [])
                : new ApiLookup<string>(null, ApiLookupStatus.Failed, [Gap(field, failure, null)]);
        });
    }

    /// <inheritdoc />
    public Task<ApiLookup<PullRequestDetails>> GetPullRequestTextAsync(CancellationToken ct)
    {
        const string title = nameof(ProviderContext.PullRequest) + "." + nameof(PullRequestRef.Title);
        const string description = nameof(ProviderContext.PullRequest) + "." + nameof(PullRequestRef.Description);

        return LookupAsync<PullRequestDetails>([title, description], async () =>
        {
            if (_pullRequest is not { } number)
                return Failed<PullRequestDetails>([title, description], "pull request number unknown");

            (PullRequestDetails? details, Failure? failure) = await GetAsync(
                string.Create(CultureInfo.InvariantCulture, $"pulls/{number}"),
                json => json.Text("title") is { Length: > 0 } text ? new PullRequestDetails(text, json.Text("body")) : null,
                ct).ConfigureAwait(false);

            // A null description next to a title is an empty one, so it is no gap (§5.3).
            return failure is null
                ? new ApiLookup<PullRequestDetails>(details, ApiLookupStatus.Found, [])
                : new ApiLookup<PullRequestDetails>(
                    null,
                    ApiLookupStatus.Failed,
                    [Gap(title, failure, PullRequestsRead), Gap(description, failure, PullRequestsRead)]);
        });
    }

    /// <inheritdoc />
    public Task<ApiLookup<PullRequestRef>> GetPullRequestOfRunAsync(CancellationToken ct)
    {
        const string field = nameof(ProviderContext.PullRequest);

        return LookupAsync<PullRequestRef>([field], async () =>
        {
            if (context.TriggeringRun is not { HeadSha: { } sha, HeadRepository: { } headRepository, IsPullRequest: true } run
                || ProviderEnvironment.ShaOf(sha) is not { } headSha)
            {
                return Failed<PullRequestRef>([field], "the triggering run's head is unknown");
            }

            (List<PullRequestRef>? found, Failure? failure) = await GetAsync(
                $"commits/{headSha}/pulls?per_page={PageSize}",
                json => Pulls(json, pull => Match(pull, headSha, headRepository, run))?.Matches,
                ct).ConfigureAwait(false);

            // 404 and 422: GitHub doesn't index the fork's commit in the base repository (§6.1).
            if (failure is not null && failure.Status is not (404 or 422))
                return new ApiLookup<PullRequestRef>(null, ApiLookupStatus.Failed, [Gap(field, failure, PullRequestsRead + " and contents: read")]);

            bool complete = true;
            if (found is not { Count: > 0 })
            {
                (found, complete, failure) = await OpenPullsAsync(pull => Match(pull, headSha, headRepository, run), ct).ConfigureAwait(false);
                if (failure is not null)
                    return new ApiLookup<PullRequestRef>(null, ApiLookupStatus.Failed, [Gap(field, failure, PullRequestsRead)]);
            }

            // One match in a cut-off list is taken (§6.2): a second one is only another pull request from
            // the same commit. The list is sorted by update time, so a pull request can move between two pages and be read twice.
            PullRequestRef[] matches = [.. found!.DistinctBy(pull => pull.Number)];
            if (matches.Length == 1)
                _pullRequest = matches[0].Number;
            return matches.Length switch
            {
                1 => new ApiLookup<PullRequestRef>(matches[0], ApiLookupStatus.Found, []),
                0 when !complete => NotFound("no pull request with this head in the 300 most recently updated open ones"),
                0 => NotFound("no open pull request has this head"),
                _ => NotFound("several pull requests have this head"),
            };
        });

        static ApiLookup<PullRequestRef> NotFound(string reason) =>
            new(null, ApiLookupStatus.NotFound, [new LookupGap(field, null, reason, null)]);
    }

    // ---- The calls ----

    private async Task<(DateTimeOffset? Value, Failure? Failure)> RunStartAsync(string path, CancellationToken ct)
    {
        (string? started, Failure? failure) = await GetAsync(path, json => json.Text("run_started_at"), ct).ConfigureAwait(false);
        return failure is null ? Time(started) : (null, failure);
    }

    // A runner runs one job at a time, so the running job on this runner is this one. Paging doesn't
    // stop at the first match: a second one on a later page makes it ambiguous.
    private async Task<(DateTimeOffset? Value, Failure? Failure)> JobStartAsync(string path, CancellationToken ct)
    {
        if (context.Runner.Name is not { } runner)
            return (null, Reason("no running job on this runner"));

        List<string?> matches = [];
        bool complete = false;
        for (int page = 1; page <= MaxJobPages && !complete; page++)
        {
            (Page<string?>? jobs, Failure? failure) = await GetAsync(
                string.Create(CultureInfo.InvariantCulture, $"{path}/jobs?per_page={PageSize}&page={page}"),
                json => Jobs(json, runner),
                ct).ConfigureAwait(false);
            if (failure is not null)
                return (null, failure);

            matches.AddRange(jobs!.Matches);
            complete = jobs.Count < PageSize;
        }

        return (matches.Count, complete) switch
        {
            (1, true) => Time(matches[0]),
            ( > 1, _) => (null, Reason("several running jobs on this runner")),
            (1, false) => (null, Reason("more than 1 000 jobs: the match can't be confirmed unique")),
            (_, true) => (null, Reason("no running job on this runner")),
            (_, false) => (null, Reason("job not found in the first 1 000 jobs")),
        };
    }

    private async Task<(List<PullRequestRef>? Found, bool Complete, Failure? Failure)> OpenPullsAsync(Func<JsonElement, PullRequestRef?> match, CancellationToken ct)
    {
        List<PullRequestRef> found = [];
        for (int page = 1; page <= MaxPullPages; page++)
        {
            (Page<PullRequestRef>? pulls, Failure? failure) = await GetAsync(
                string.Create(CultureInfo.InvariantCulture, $"pulls?state=open&sort=updated&direction=desc&per_page={PageSize}&page={page}"),
                json => Pulls(json, match),
                ct).ConfigureAwait(false);
            if (failure is not null)
                return (null, false, failure);

            found.AddRange(pulls!.Matches);
            if (pulls.Count < PageSize)
                return (found, true, null);
        }

        return (found, false, null);
    }

    // ---- The responses ----

    private static Page<string?>? Jobs(JsonElement json, string runner)
    {
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("jobs", out JsonElement jobs) || jobs.ValueKind != JsonValueKind.Array)
            return null;

        return new Page<string?>(
            jobs.GetArrayLength(),
            [
                .. jobs.EnumerateArray()
                    .Where(job => string.Equals(job.Text("status"), "in_progress", StringComparison.Ordinal)
                        && string.Equals(job.Text("runner_name"), runner, StringComparison.Ordinal))
                    .Select(job => job.Text("started_at")),
            ]);
    }

    private static Page<PullRequestRef>? Pulls(JsonElement json, Func<JsonElement, PullRequestRef?> match) =>
        json.ValueKind == JsonValueKind.Array
            ? new Page<PullRequestRef>(json.GetArrayLength(), [.. json.EnumerateArray().Select(match).OfType<PullRequestRef>()])
            : null;

    // GitHub names are case-insensitive; a deleted fork has no head.repo and never matches.
    private PullRequestRef? Match(JsonElement pull, string headSha, string headRepository, TriggeringRunRef run)
    {
        bool matches = string.Equals(pull.Text("head", "sha"), headSha, StringComparison.Ordinal)
            && string.Equals(pull.Text("head", "repo", "full_name"), headRepository, StringComparison.OrdinalIgnoreCase)
            && string.Equals(pull.Text("base", "repo", "full_name"), context.Repository, StringComparison.OrdinalIgnoreCase)
            && string.Equals(pull.Text("state"), "open", StringComparison.Ordinal);
        if (!matches || ProviderEnvironment.PositiveNumber(pull.Text("number")) is not { } number)
            return null;

        // The head and the fork flag come from the trusted payload, not from the response (Spec 008 §6).
        return new PullRequestRef
        {
            Number = number,
            BaseBranch = ProviderEnvironment.Trimmed(pull.Text("base", "ref")),
            HeadBranch = ProviderEnvironment.Trimmed(pull.Text("head", "ref")),
            HeadSha = headSha,
            IsFork = run.IsFork,
        };
    }

    private static string? BranchName(string? value)
    {
        string? branch = ProviderEnvironment.BranchOf(value);
        return branch is { Length: < 256 } && !branch.Any(char.IsControl) ? branch : null;
    }

    // ISO 8601 with an offset; without one the time would depend on this machine's zone.
    private static (DateTimeOffset? Value, Failure? Failure) Time(string? value) =>
        value is not null
            && (value.EndsWith('Z') || (value.Length > 6 && value[^6] is '+' or '-'))
            && DateTimeOffset.TryParseExact(
                value, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTimeOffset time)
            ? (time, null)
            : (null, UnexpectedResponse);

    // ---- The preconditions ----

    private async Task<ApiLookup<T>> LookupAsync<T>(string[] fields, Func<Task<ApiLookup<T>>> lookup)
    {
        // Spec 008 §5's capability already says there is no token.
        if (token is null)
            return new ApiLookup<T>(default, ApiLookupStatus.NoToken, []);
        if (_repository is null)
            return Failed<T>(fields, "repository name has an unexpected shape");

        _started ??= time.GetTimestamp();
        return await lookup().ConfigureAwait(false);
    }

    // ---- One request ----

    // One retry on a rate limit, a 5xx or no answer, as the comment client's calls (Spec 035 §9.3).
    private async Task<(T? Value, Failure? Failure)> GetAsync<T>(string path, Func<JsonElement, T?> read, CancellationToken ct)
        where T : class
    {
        TimeSpan left = Budget - time.GetElapsedTime(_started!.Value);
        if (left <= TimeSpan.Zero)
            return (null, TimeLimit);

        using var deadline = new CancellationTokenSource(left, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            (T? value, Failure? failure) = await SendAsync(path, read, linked.Token).ConfigureAwait(false);
            if (failure is not { Kind: VcsFailureKind.RateLimited or VcsFailureKind.Transient })
                return (value, failure);

            TimeSpan wait = failure.RetryAfter ?? DefaultRetryWait;
            if (wait > MaxRetryWait)
                return (null, failure);

            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, linked.Token).ConfigureAwait(false);
            return await SendAsync(path, read, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // The deadline's own cancellation, never the caller's, which propagates.
            return (null, TimeLimit);
        }
    }

    private async Task<(T? Value, Failure? Failure)> SendAsync<T>(string path, Func<JsonElement, T?> read, CancellationToken ct)
        where T : class
    {
        try
        {
            using HttpRequestMessage request = GitHubApi.Request(HttpMethod.Get, Address(path), token!.Token);
            using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            // The client's timeout ends with the headers, so the body gets its own.
            using var slow = new CancellationTokenSource(BodyTimeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, slow.Token);
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, linked.Token).ConfigureAwait(false);

            DateTimeOffset now = time.GetUtcNow();
            VcsCallFailure? rateLimit = await GitHubApi.RateLimitAsync(response, path, now, ct).ConfigureAwait(false);
            if (VcsHttpResponse.Map(response, path, now, rateLimit) is { } failure)
                return (null, FailureOf(failure));

            using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
            return read(json.RootElement) is { } value ? (value, null) : (null, UnexpectedResponse);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return (null, Reason("response too large"));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return (null, new Failure(VcsFailureKind.Transient, null, "the provider didn't answer"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: a string with a lone surrogate.
            return (null, UnexpectedResponse);
        }
    }

    private Uri Address(string path) =>
        _repository!.Address(
            $"repos/{GitHubApi.Segment(_repository.Owner)}/{GitHubApi.Segment(_repository.Name)}" + (path.Length == 0 ? string.Empty : "/" + path));

    private string? RunId() =>
        context.RunId is { Length: > 0 and <= 20 } runId && runId.All(char.IsAsciiDigit) ? runId : null;

    // "." and ".." would be resolved away from the address.
    private static VcsRepositoryRef? RepositoryOf(ProviderContext context) =>
        VcsRepositoryRef.For(context) is { } repository
            && repository.Owner is not ("." or "..")
            && repository.Name is not ("." or "..")
            ? repository
            : null;

    private static Failure FailureOf(VcsCallFailure failure) => new(
        failure.Kind,
        failure.HttpStatus,
        failure.Kind switch
        {
            VcsFailureKind.Unauthorized => "unauthorized",
            VcsFailureKind.Forbidden => "forbidden",
            VcsFailureKind.NotFound => "not found",
            VcsFailureKind.RateLimited => "rate limited",
            VcsFailureKind.Transient => "the provider didn't answer",
            _ when failure.HttpStatus is >= 300 and < 400 => "unexpected redirect",
            _ => "unexpected response",
        },
        failure.RetryAfter);

    private static Failure Reason(string reason) => new(VcsFailureKind.Unexpected, null, reason);

    private static ApiLookup<T> Failed<T>(string[] fields, string reason) =>
        new(default, ApiLookupStatus.Failed, [.. fields.Select(field => new LookupGap(field, null, reason, null))]);

    private static LookupGap Gap(string field, Failure failure, string? permission) => new(
        field,
        failure.Status,
        failure.Reason,
        failure.Kind is VcsFailureKind.Unauthorized or VcsFailureKind.Forbidden ? permission : null);

    private sealed record Failure(VcsFailureKind Kind, int? Status, string Reason, TimeSpan? RetryAfter = null);

    private sealed record Page<T>(int Count, List<T> Matches);
}
