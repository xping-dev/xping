// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Infrastructure/Xping.Providers/VcsIntegration/GitLab/GitLabVcsProvider.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Globalization;
using System.Text.Json;

using Xping.Providers.Comments;
using Xping.Session.Models.Runs;

namespace Xping.Providers.GitLab;

/// <summary>
/// Merge-request comments on GitLab.com and self-managed GitLab, through the notes API. The pull-request
/// number is the merge request's <c>iid</c>. The comment reference is <c>{"projectId":42,"noteId":987}</c>.
/// </summary>
internal sealed class GitLabVcsProvider(HttpClient http, TimeProvider timeProvider) : IVcsProvider
{
    private const int MaxPages = 3;
    private const int PageSize = 100;

    private static readonly JsonSerializerOptions RefJson = new(JsonSerializerDefaults.Web);

    public CiProvider Provider => CiProvider.GitLab;

    public async Task<VcsCallResult<VcsRepositoryRef>> ResolveRepositoryAsync(
        VcsRepositoryRef repo,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Resolving the GitLab project";
        Uri uri = repo.Address($"projects/{GitLabApi.PathSegment(repo)}");

        return await SendAsync(HttpMethod.Get, uri, credential, null, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                long id = json.RootElement.GetProperty("id").GetInt64();
                return VcsCallResult<VcsRepositoryRef>.Success(repo with { ExternalRepositoryId = Id(id) });
            }).ConfigureAwait(false);
    }

    public async Task<VcsCallResult<VcsCommentRef>> CreateCommentAsync(
        VcsRepositoryRef repo,
        int pullRequestNumber,
        string body,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Creating the GitLab note";
        Uri uri = NotesUri(repo, GitLabApi.ProjectSegment(repo), pullRequestNumber, string.Empty);

        return await SendAsync(HttpMethod.Post, uri, credential, new { body }, operation, ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return NoteRef(json.RootElement, repo) is { } created
                    ? VcsCallResult<VcsCommentRef>.Success(created)
                    : VcsCallResult<VcsCommentRef>.Fail(new VcsCallFailure(VcsFailureKind.Unexpected,
                        $"{operation}: GitLab answered without a project id", null, null));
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
        const string operation = "Updating the GitLab note";
        if (ParseRef(comment) is not { } note)
            return VcsCallResult.Fail(InvalidRef(operation));

        Uri uri = NotesUri(repo, Id(note.ProjectId), pullRequestNumber, "/" + Id(note.NoteId));

        VcsCallResult<bool> result = await SendAsync(HttpMethod.Put, uri, credential, new { body }, operation, ct,
            _ => Task.FromResult(VcsCallResult<bool>.Success(true))).ConfigureAwait(false);

        return result.IsSuccess ? VcsCallResult.Success : VcsCallResult.Fail(result.Failure!);
    }

    public async Task<VcsCallResult<VcsComment?>> FindOwnCommentAsync(
        VcsRepositoryRef repo,
        int pullRequestNumber,
        string marker,
        VcsCredential credential,
        CancellationToken ct)
    {
        const string operation = "Listing the GitLab notes";

        // Project access tokens and personal tokens both answer /user with their own account.
        VcsCallResult<long> self = await SendAsync(HttpMethod.Get, repo.Address("user"), credential, null,
            "Reading the GitLab token's user", ct,
            async response =>
            {
                using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                return VcsCallResult<long>.Success(json.RootElement.GetProperty("id").GetInt64());
            }).ConfigureAwait(false);
        if (!self.IsSuccess)
            return VcsCallResult<VcsComment?>.Fail(self.Failure!);

        // Newest first: the first own match is the comment to update.
        for (int page = 1; page <= MaxPages; page++)
        {
            Uri uri = NotesUri(repo, GitLabApi.ProjectSegment(repo), pullRequestNumber,
                $"?per_page={Id(PageSize)}&order_by=created_at&sort=desc&page={Id(page)}");

            VcsCallResult<PageScan> scan = await SendAsync(HttpMethod.Get, uri, credential, null, operation, ct,
                async response =>
                {
                    using JsonDocument json = await ReadJsonAsync(response, ct).ConfigureAwait(false);
                    return VcsCallResult<PageScan>.Success(ScanPage(json.RootElement, repo, marker, self.Value));
                }).ConfigureAwait(false);

            if (!scan.IsSuccess)
                return VcsCallResult<VcsComment?>.Fail(scan.Failure!);

            if (scan.Value!.Found is { } found)
                return VcsCallResult<VcsComment?>.Success(found);

            if (scan.Value.Count < PageSize)
                break;
        }

        return VcsCallResult<VcsComment?>.Success(null);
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
            using HttpRequestMessage request = GitLabApi.Request(method, uri, credential.Token, jsonBody);
            using HttpResponseMessage response = await http.SendAsync(request, ct).ConfigureAwait(false);

            // GitLab's only rate-limit shape is 429 with Retry-After, which the shared mapping reads.
            VcsCallFailure? failure = VcsHttpResponse.Map(response, operation, timeProvider.GetUtcNow());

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

    private static Uri NotesUri(VcsRepositoryRef repo, string projectSegment, int mergeRequestIid, string suffix) =>
        repo.Address($"projects/{projectSegment}/merge_requests/{Id(mergeRequestIid)}/notes{suffix}");

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable streamScope = stream.ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    private static PageScan ScanPage(JsonElement notes, VcsRepositoryRef repo, string marker, long selfId)
    {
        int count = 0;
        foreach (JsonElement note in notes.EnumerateArray())
        {
            count++;

            // System notes ("added 1 commit", "changed the description") are GitLab's, never ours.
            if (note.TryGetProperty("system", out JsonElement system) && system.ValueKind == JsonValueKind.True)
                continue;

            if (note.TryGetProperty("body", out JsonElement body) &&
                body.ValueKind == JsonValueKind.String &&
                body.GetString() is { } text &&
                text.StartsWith(marker, StringComparison.Ordinal) &&
                AuthorId(note) == selfId &&
                NoteRef(note, repo) is { } found)
            {
                return new PageScan(count, new VcsComment(found, text));
            }
        }

        return new PageScan(count, null);
    }

    private static long? AuthorId(JsonElement note) =>
        note.TryGetProperty("author", out JsonElement author) &&
        author.ValueKind == JsonValueKind.Object &&
        author.TryGetProperty("id", out JsonElement id) &&
        id.ValueKind == JsonValueKind.Number &&
        id.TryGetInt64(out long value)
            ? value
            : null;

    /// <summary>
    /// The reference to a note: its <c>project_id</c> when GitLab sends one, else the resolved project id
    /// of <paramref name="repo"/>. Null when neither is known.
    /// </summary>
    private static VcsCommentRef? NoteRef(JsonElement note, VcsRepositoryRef repo)
    {
        long noteId = note.GetProperty("id").GetInt64();

        long? projectId = note.TryGetProperty("project_id", out JsonElement project) && project.ValueKind == JsonValueKind.Number
            ? project.GetInt64()
            : long.TryParse(repo.ExternalRepositoryId, NumberStyles.None, CultureInfo.InvariantCulture, out long resolved)
                ? resolved
                : null;

        return projectId is { } id
            ? new VcsCommentRef(JsonSerializer.Serialize(new GitLabNoteRef(id, noteId), RefJson))
            : null;
    }

    private static GitLabNoteRef? ParseRef(VcsCommentRef comment)
    {
        try
        {
            return JsonSerializer.Deserialize<GitLabNoteRef>(comment.Json, RefJson) is { ProjectId: > 0, NoteId: > 0 } note
                ? note
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static VcsCallFailure InvalidRef(string operation) =>
        new(VcsFailureKind.Unexpected, $"{operation}: the stored comment reference is not a GitLab one", null, null);

    private sealed record GitLabNoteRef(long ProjectId, long NoteId);

    private sealed record PageScan(int Count, VcsComment? Found);
}
