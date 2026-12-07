// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Infrastructure/Xping.Providers/VcsIntegration/GitHub/GitHubVcsProvider.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Xping.Providers.Comments;
using Xping.Session.Models.Runs;

namespace Xping.Providers.GitHub;

/// <summary>
/// Pull-request comments on GitHub and GitHub Enterprise Server, through the issue comments API.
/// The comment reference is <c>{"commentId":123}</c>.
/// </summary>
internal sealed partial class GitHubVcsProvider(HttpClient http, TimeProvider timeProvider) : IVcsProvider
{
    private const int MaxPages = 3;
    private const int PageSize = 100;

    private static readonly JsonSerializerOptions RefJson = new(JsonSerializerDefaults.Web);

    public CiProvider Provider => CiProvider.GitHub;

    public Task<VcsCallResult<VcsRepositoryRef>> ResolveRepositoryAsync(
        VcsRepositoryRef repo,
        VcsCredential credential,
        CancellationToken ct) =>
        Task.FromResult(VcsCallResult<VcsRepositoryRef>.Success(repo));

    public async Task<VcsCallResult<VcsCommentRef>> CreateCommentAsync(
        VcsRepositoryRef repo,
        int pullRequestNumber,
        string body,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Creating the GitHub comment";
        Uri uri = RepoUri(repo, $"issues/{Id(pullRequestNumber)}/comments");

        return await SendAsync(HttpMethod.Post, uri, credential, new { body }, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return VcsCallResult<VcsCommentRef>.Success(ToRef(json.RootElement.GetProperty("id").GetInt64()));
            }).ConfigureAwait(false);
    }

    public async Task<VcsCallResult> UpdateCommentAsync(
        VcsRepositoryRef repo,
        int pullRequestNumber,
        VcsCommentRef comment,
        string body,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Updating the GitHub comment";
        if (ParseRef(comment) is not { } commentId)
            return VcsCallResult.Fail(InvalidRef(operation));

        Uri uri = RepoUri(repo, $"issues/comments/{Id(commentId)}");

        VcsCallResult<bool> result = await SendAsync(HttpMethod.Patch, uri, credential, new { body }, operation, ct,
            _ => Task.FromResult(VcsCallResult<bool>.Success(true))).ConfigureAwait(false);

        return result.IsSuccess ? VcsCallResult.Success : VcsCallResult.Fail(result.Failure!);
    }

    /// <remarks>
    /// The issue comments API lists oldest first with no order parameter, so the first page's
    /// <c>Link: rel="last"</c> names the newest page, and the scan walks back from there.
    /// </remarks>
    public async Task<VcsCallResult<VcsComment?>> FindOwnCommentAsync(
        VcsRepositoryRef repo,
        int pullRequestNumber,
        string marker,
        VcsCredential credential,
        CancellationToken ct)
    {
        VcsCallResult<Identity> identity = await IdentityAsync(repo, credential, ct).ConfigureAwait(false);
        if (!identity.IsSuccess)
            return VcsCallResult<VcsComment?>.Fail(identity.Failure!);

        VcsCallResult<Page> first = await PageAsync(repo, pullRequestNumber, 1, credential, ct).ConfigureAwait(false);
        if (!first.IsSuccess)
            return VcsCallResult<VcsComment?>.Fail(first.Failure!);

        int last = Math.Max(first.Value!.LastPage ?? 1, 1);
        for (int page = last; page >= 1 && page > last - MaxPages; page--)
        {
            Page comments;
            if (page == 1)
            {
                comments = first.Value;
            }
            else
            {
                VcsCallResult<Page> fetched = await PageAsync(repo, pullRequestNumber, page, credential, ct).ConfigureAwait(false);
                if (!fetched.IsSuccess)
                    return VcsCallResult<VcsComment?>.Fail(fetched.Failure!);
                comments = fetched.Value!;
            }

            for (int i = comments.Comments.Count - 1; i >= 0; i--)
            {
                Comment comment = comments.Comments[i];
                if (comment.Body.StartsWith(marker, StringComparison.Ordinal) && identity.Value!.Wrote(comment))
                    return VcsCallResult<VcsComment?>.Success(new VcsComment(ToRef(comment.Id), comment.Body));
            }
        }

        return VcsCallResult<VcsComment?>.Success(null);
    }

    // GET /user names a token's own account. An installation token (GITHUB_TOKEN, an app token) gets
    // 403 there: its comments are by a bot account, and a person can't be one.
    private async Task<VcsCallResult<Identity>> IdentityAsync(VcsRepositoryRef repo, VcsCredential credential, CancellationToken ct)
    {
        const string operation = "Reading the GitHub token's user";
        VcsCallResult<Identity> result = await SendAsync(HttpMethod.Get, repo.Address("user"), credential, null, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return VcsCallResult<Identity>.Success(new Identity(json.RootElement.GetProperty("login").GetString()!));
            }).ConfigureAwait(false);

        return result.Failure is { Kind: VcsFailureKind.Forbidden }
            ? VcsCallResult<Identity>.Success(new Identity(null))
            : result;
    }

    private Task<VcsCallResult<Page>> PageAsync(
        VcsRepositoryRef repo, int pullRequestNumber, int page, VcsCredential credential, CancellationToken ct)
    {
        const string operation = "Listing the GitHub comments";
        Uri uri = RepoUri(repo, $"issues/{Id(pullRequestNumber)}/comments?per_page={Id(PageSize)}&page={Id(page)}");

        return SendAsync(HttpMethod.Get, uri, credential, null, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                List<Comment> comments = [];
                foreach (JsonElement comment in json.RootElement.EnumerateArray())
                {
                    if (!comment.TryGetProperty("body", out JsonElement body) || body.ValueKind != JsonValueKind.String)
                        continue;

                    JsonElement user = comment.TryGetProperty("user", out JsonElement u) && u.ValueKind == JsonValueKind.Object ? u : default;
                    comments.Add(new Comment(
                        comment.GetProperty("id").GetInt64(),
                        body.GetString()!,
                        Text(user, "login"),
                        Text(user, "type")));
                }

                return VcsCallResult<Page>.Success(new Page(comments, LastPage(response)));
            });
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "The success callback goes last so each call site ends in a lambda block.")]
    private async Task<VcsCallResult<T>> SendAsync<T>(
        HttpMethod method,
        Uri uri,
        VcsCredential credential,
        object? jsonBody,
        string operation,
        CancellationToken ct,
        Func<HttpResponseMessage, Task<VcsCallResult<T>>> onSuccess)
    {
        try
        {
            using HttpRequestMessage request = GitHubApi.Request(method, uri, credential.Token, jsonBody);
            using HttpResponseMessage response = await http.SendAsync(request, ct).ConfigureAwait(false);

            DateTimeOffset now = timeProvider.GetUtcNow();
            VcsCallFailure? failure = VcsHttpResponse.Map(response, operation, now,
                await GitHubApi.RateLimitAsync(response, operation, now, ct).ConfigureAwait(false));

            return failure is null ? await onSuccess(response).ConfigureAwait(false) : VcsCallResult<T>.Fail(failure);
        }
        catch (Exception ex) when (VcsHttpResponse.MapException(ex, operation, ct) is { } transport)
        {
            return VcsCallResult<T>.Fail(transport);
        }
        catch (Exception ex) when (VcsHttpResponse.MapMalformed(ex, operation) is { } malformed)
        {
            return VcsCallResult<T>.Fail(malformed);
        }
    }

    private static Uri RepoUri(VcsRepositoryRef repo, string relative) =>
        repo.Address($"repos/{GitHubApi.Segment(repo.Owner)}/{GitHubApi.Segment(repo.Name)}/{relative}");

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable streamScope = stream.ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    // Only the page number is taken from the link: the request is built again under ApiUrl, so no
    // URL from a response is ever called.
    private static int? LastPage(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out IEnumerable<string>? values))
            return null;

        foreach (string link in values.SelectMany(v => v.Split(',')))
        {
            if (!link.Contains("rel=\"last\"", StringComparison.Ordinal))
                continue;

            Match page = PageParameter().Match(link);
            if (page.Success && int.TryParse(page.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                return number;
        }

        return null;
    }

    private static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static VcsCommentRef ToRef(long commentId) =>
        new(JsonSerializer.Serialize(new GitHubCommentRef(commentId), RefJson));

    private static long? ParseRef(VcsCommentRef comment)
    {
        try
        {
            return JsonSerializer.Deserialize<GitHubCommentRef>(comment.Json, RefJson)?.CommentId;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static VcsCallFailure InvalidRef(string operation) =>
        new(VcsFailureKind.Unexpected, $"{operation}: the stored comment reference is not a GitHub one", null, null);

    [GeneratedRegex(@"[?&]page=(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex PageParameter();

    private sealed record GitHubCommentRef(long CommentId);

    private sealed record Comment(long Id, string Body, string? Login, string? Type);

    private sealed record Page(IReadOnlyList<Comment> Comments, int? LastPage);

    /// <summary>Whose comments are the token's own: its login, or any bot when the token can't read <c>/user</c>.</summary>
    private sealed record Identity(string? Login)
    {
        public bool Wrote(Comment comment) => Login is null
            ? string.Equals(comment.Type, "Bot", StringComparison.Ordinal)
            : string.Equals(comment.Login, Login, StringComparison.OrdinalIgnoreCase);
    }
}
