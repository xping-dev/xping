// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Infrastructure/Xping.Providers/VcsIntegration/AzureDevOps/AzureDevOpsVcsProvider.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Globalization;
using System.Text.Json;

using Xping.Providers.Comments;
using Xping.Session.Models.Runs;

namespace Xping.Providers.AzureDevOps;

/// <summary>
/// Pull-request comments on Azure Repos (Azure DevOps Services and Server), as the first comment of a
/// thread the client opens with the configured status (<c>closed</c>), so the comment never blocks a
/// policy that requires every thread resolved. <see cref="VcsRepositoryRef.ApiUrl"/> is the collection
/// URI and <see cref="VcsRepositoryRef.Owner"/> the project. The comment reference is
/// <c>{"repositoryId":"guid","threadId":148,"commentId":1}</c>.
/// </summary>
internal sealed class AzureDevOpsVcsProvider(
    HttpClient http,
    TimeProvider timeProvider,
    AzureDevOpsCommentOptions? options = null) : IVcsProvider
{
    private static readonly JsonSerializerOptions RefJson = new(JsonSerializerDefaults.Web);

    private readonly AzureDevOpsCommentOptions _options = options ?? new AzureDevOpsCommentOptions();

    public CiProvider Provider => CiProvider.AzureDevOps;

    public async Task<VcsCallResult<VcsRepositoryRef>> ResolveRepositoryAsync(
        VcsRepositoryRef repo,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Resolving the Azure Repos repository";
        Uri uri = Address(repo, $"git/repositories/{Uri.EscapeDataString(repo.Name)}");

        return await SendAsync(HttpMethod.Get, uri, credential, null, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return json.RootElement.TryGetProperty("id", out JsonElement id) &&
                       id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } repositoryId
                    ? VcsCallResult<VcsRepositoryRef>.Success(repo with { ExternalRepositoryId = repositoryId })
                    : VcsCallResult<VcsRepositoryRef>.Fail(new VcsCallFailure(VcsFailureKind.Unexpected,
                        $"{operation}: Azure DevOps answered without a repository id", null, null));
            }).ConfigureAwait(false);
    }

    public async Task<VcsCallResult<VcsCommentRef>> CreateCommentAsync(
        VcsRepositoryRef repo,
        int pullRequestNumber,
        string body,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Creating the Azure Repos thread";
        if (repo.ExternalRepositoryId is not { } repositoryId)
            return VcsCallResult<VcsCommentRef>.Fail(Unresolved(operation));

        Uri uri = ThreadsUri(repo, repositoryId, pullRequestNumber, string.Empty);
        var thread = new
        {
            comments = new[] { new { parentCommentId = 0, content = body, commentType = "text" } },
            status = _options.ThreadStatus
        };

        return await SendAsync(HttpMethod.Post, uri, credential, thread, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return ThreadRef(json.RootElement, repositoryId) is { } created
                    ? VcsCallResult<VcsCommentRef>.Success(created)
                    : VcsCallResult<VcsCommentRef>.Fail(new VcsCallFailure(VcsFailureKind.Unexpected,
                        $"{operation}: Azure DevOps answered without a comment", null, null));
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
        const string operation = "Updating the Azure Repos comment";
        if (ParseRef(comment) is not { } thread)
            return VcsCallResult.Fail(InvalidRef(operation));

        Uri uri = ThreadsUri(repo, thread.RepositoryId, pullRequestNumber, $"/{Id(thread.ThreadId)}/comments/{Id(thread.CommentId)}");

        // Azure DevOps accepts an edit of a deleted comment and answers 200 with isDeleted; the comment
        // stays hidden, so that is the comment gone.
        VcsCallResult<bool> result = await SendAsync(HttpMethod.Patch, uri, credential, new { content = body }, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return IsDeleted(json.RootElement)
                    ? VcsCallResult<bool>.Fail(new VcsCallFailure(VcsFailureKind.NotFound,
                        $"{operation}: the comment is deleted", 200, null))
                    : VcsCallResult<bool>.Success(true);
            }).ConfigureAwait(false);

        return result.IsSuccess ? VcsCallResult.Success : VcsCallResult.Fail(result.Failure!);
    }

    public async Task<VcsCallResult<VcsComment?>> FindOwnCommentAsync(
        VcsRepositoryRef repo,
        int pullRequestNumber,
        string marker,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Listing the Azure Repos threads";
        if (repo.ExternalRepositoryId is not { } repositoryId)
            return VcsCallResult<VcsComment?>.Fail(Unresolved(operation));

        // At collection level: the token's own identity, whatever the project.
        VcsCallResult<string> self = await SendAsync(HttpMethod.Get, repo.Address("_apis/connectionData"), credential, null,
            "Reading the Azure DevOps token's identity", ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return VcsCallResult<string>.Success(
                    json.RootElement.GetProperty("authenticatedUser").GetProperty("id").GetString()!);
            }).ConfigureAwait(false);
        if (!self.IsSuccess)
            return VcsCallResult<VcsComment?>.Fail(self.Failure!);

        // The threads list is not paged: one call returns every thread of the pull request, oldest first.
        Uri uri = ThreadsUri(repo, repositoryId, pullRequestNumber, string.Empty);
        return await SendAsync(HttpMethod.Get, uri, credential, null, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return VcsCallResult<VcsComment?>.Success(FindOwn(json.RootElement, repositoryId, marker, self.Value!));
            }).ConfigureAwait(false);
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
            using HttpRequestMessage request = AzureDevOpsApi.Request(method, uri, credential.Token, jsonBody);
            using HttpResponseMessage response = await http.SendAsync(request, ct).ConfigureAwait(false);

            // Azure DevOps rate-limits with 429 and Retry-After, which the shared mapping reads.
            VcsCallFailure? failure = VcsHttpResponse.Map(response, operation, timeProvider.GetUtcNow()) ?? SignInPage(response, operation);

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

    /// <summary>
    /// Azure DevOps answers a revoked, expired or wrong PAT with 203 and its HTML sign-in page; that is
    /// the token refused. A redirect to the page isn't followed and is already a failure.
    /// </summary>
    private static VcsCallFailure? SignInPage(HttpResponseMessage response, string operation) =>
        response.StatusCode == System.Net.HttpStatusCode.NonAuthoritativeInformation ||
        response.Content.Headers.ContentType?.MediaType == "text/html"
            ? new VcsCallFailure(VcsFailureKind.Unauthorized,
                $"{operation} returned the Azure DevOps sign-in page (HTTP {(int)response.StatusCode})", (int)response.StatusCode, null)
            : null;

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable streamScope = stream.ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary><paramref name="path"/> under the project's <c>_apis</c>, with the API version.</summary>
    private static Uri Address(VcsRepositoryRef repo, string path) =>
        repo.Address($"{Uri.EscapeDataString(repo.Owner)}/_apis/{path}" +
            (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + AzureDevOpsApi.ApiVersion);

    private static Uri ThreadsUri(VcsRepositoryRef repo, string repositoryId, int pullRequestId, string suffix) =>
        Address(repo,
            $"git/repositories/{Uri.EscapeDataString(repositoryId)}/pullRequests/{Id(pullRequestId)}/threads{suffix}");

    // Newest first: the list is oldest first, so it is walked in reverse.
    private static VcsComment? FindOwn(JsonElement root, string repositoryId, string marker, string selfId)
    {
        if (!root.TryGetProperty("value", out JsonElement threads) || threads.ValueKind != JsonValueKind.Array)
            return null;

        JsonElement[] all = [.. threads.EnumerateArray()];
        for (int i = all.Length - 1; i >= 0; i--)
        {
            JsonElement thread = all[i];
            if (IsDeleted(thread) ||
                !thread.TryGetProperty("comments", out JsonElement comments) ||
                comments.ValueKind != JsonValueKind.Array ||
                comments.GetArrayLength() == 0)
                continue;

            JsonElement first = comments[0];
            if (!IsDeleted(first) &&
                first.TryGetProperty("content", out JsonElement content) &&
                content.ValueKind == JsonValueKind.String &&
                content.GetString() is { } body &&
                body.StartsWith(marker, StringComparison.Ordinal) &&
                string.Equals(AuthorId(first), selfId, StringComparison.OrdinalIgnoreCase) &&
                ThreadRef(thread, repositoryId) is { } found)
            {
                return new VcsComment(found, body);
            }
        }

        return null;
    }

    private static string? AuthorId(JsonElement comment) =>
        comment.TryGetProperty("author", out JsonElement author) &&
        author.ValueKind == JsonValueKind.Object &&
        author.TryGetProperty("id", out JsonElement id) &&
        id.ValueKind == JsonValueKind.String
            ? id.GetString()
            : null;

    private static bool IsDeleted(JsonElement element) =>
        element.TryGetProperty("isDeleted", out JsonElement deleted) && deleted.ValueKind == JsonValueKind.True;

    /// <summary>The reference to a thread's first comment, or null when the thread carries none.</summary>
    private static VcsCommentRef? ThreadRef(JsonElement thread, string repositoryId)
    {
        if (!thread.TryGetProperty("id", out JsonElement threadId) || threadId.ValueKind != JsonValueKind.Number ||
            !thread.TryGetProperty("comments", out JsonElement comments) || comments.ValueKind != JsonValueKind.Array ||
            comments.GetArrayLength() == 0 ||
            !comments[0].TryGetProperty("id", out JsonElement commentId) || commentId.ValueKind != JsonValueKind.Number)
            return null;

        return new VcsCommentRef(JsonSerializer.Serialize(
            new AzureDevOpsThreadRef(repositoryId, threadId.GetInt64(), commentId.GetInt64()), RefJson));
    }

    private static AzureDevOpsThreadRef? ParseRef(VcsCommentRef comment)
    {
        try
        {
            return JsonSerializer.Deserialize<AzureDevOpsThreadRef>(comment.Json, RefJson) is
            { RepositoryId.Length: > 0, ThreadId: > 0, CommentId: > 0 } thread
                ? thread
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static VcsCallFailure InvalidRef(string operation) =>
        new(VcsFailureKind.Unexpected, $"{operation}: the stored comment reference is not an Azure DevOps one", null, null);

    private static VcsCallFailure Unresolved(string operation) =>
        new(VcsFailureKind.Unexpected, $"{operation}: the repository id is not resolved", null, null);

    private sealed record AzureDevOpsThreadRef(string RepositoryId, long ThreadId, long CommentId);
}
