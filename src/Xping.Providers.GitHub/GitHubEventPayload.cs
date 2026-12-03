// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;

namespace Xping.Providers.GitHub;

/// <summary>
/// The parts of the GitHub Actions event payload (the file at <c>GITHUB_EVENT_PATH</c>) the reader
/// uses. Read field by field from a <see cref="JsonDocument"/>, so one field of an unexpected type
/// leaves that field unknown instead of the whole payload.
/// </summary>
internal sealed record GitHubEventPayload
{
    /// <summary>The largest event file read (§4): a larger one is left unread.</summary>
    public const long MaxBytes = 16 * 1024 * 1024;

    /// <summary><c>repository.default_branch</c>.</summary>
    public string? DefaultBranch { get; init; }

    /// <summary><c>repository.full_name</c>.</summary>
    public string? RepositoryFullName { get; init; }

    /// <summary><c>pull_request</c>, on <c>pull_request</c> and <c>pull_request_target</c>.</summary>
    public EventPullRequest? PullRequest { get; init; }

    /// <summary><c>merge_group</c>, on <c>merge_group</c>.</summary>
    public EventMergeGroup? MergeGroup { get; init; }

    /// <summary><c>workflow_run</c>, on <c>workflow_run</c>.</summary>
    public EventWorkflowRun? WorkflowRun { get; init; }

    /// <summary>Reads the payload at <paramref name="path"/>.</summary>
    /// <returns>The payload; <see langword="null"/> when the file is missing, larger than <see cref="MaxBytes"/>, unreadable or not a JSON object.</returns>
    public static GitHubEventPayload? Read(string path)
    {
        byte[] bytes;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length > MaxBytes)
                return null;
            bytes = new byte[file.Length];
            file.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        return Parse(bytes);
    }

    /// <summary>Parses a payload; <see langword="null"/> when it isn't a JSON object.</summary>
    public static GitHubEventPayload? Parse(ReadOnlySpan<byte> json)
    {
        // A span doesn't skip a BOM the way the stream overloads do.
        ReadOnlySpan<byte> bom = [0xEF, 0xBB, 0xBF];
        if (json.StartsWith(bom))
            json = json[bom.Length..];

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json.ToArray());
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            return new GitHubEventPayload
            {
                DefaultBranch = root.Text("repository", "default_branch"),
                RepositoryFullName = root.Text("repository", "full_name"),
                PullRequest = root.Child("pull_request") is { } pr ? EventPullRequest.From(pr) : null,
                MergeGroup = root.Child("merge_group") is { } group
                    ? new EventMergeGroup(group.Text("base_sha"), group.Text("base_ref"))
                    : null,
                WorkflowRun = root.Child("workflow_run") is { } run ? EventWorkflowRun.From(run) : null,
            };
        }
    }

    /// <summary>An event's <c>pull_request</c>.</summary>
    internal sealed record EventPullRequest
    {
        /// <summary><c>number</c>, as written (validated by the reader).</summary>
        public string? Number { get; init; }

        /// <summary><c>title</c>.</summary>
        public string? Title { get; init; }

        /// <summary><c>body</c>.</summary>
        public string? Body { get; init; }

        /// <summary><c>head.sha</c>.</summary>
        public string? HeadSha { get; init; }

        /// <summary><c>base.sha</c>.</summary>
        public string? BaseSha { get; init; }

        /// <summary><c>head.repo.full_name</c>.</summary>
        public string? HeadRepository { get; init; }

        /// <summary>Whether <c>head.repo</c> is <c>null</c>: the fork was deleted.</summary>
        public bool HeadRepositoryDeleted { get; init; }

        /// <summary><c>base.repo.full_name</c>.</summary>
        public string? BaseRepository { get; init; }

        /// <summary><c>user.login</c>.</summary>
        public string? UserLogin { get; init; }

        /// <summary><c>user.type</c>.</summary>
        public string? UserType { get; init; }

        internal static EventPullRequest From(JsonElement pr) => new()
        {
            Number = pr.Text("number"),
            Title = pr.Text("title"),
            Body = pr.Text("body"),
            HeadSha = pr.Text("head", "sha"),
            BaseSha = pr.Text("base", "sha"),
            HeadRepository = pr.Text("head", "repo", "full_name"),
            HeadRepositoryDeleted = pr.Child("head") is { } head
                && head.TryGetProperty("repo", out JsonElement repo)
                && repo.ValueKind == JsonValueKind.Null,
            BaseRepository = pr.Text("base", "repo", "full_name"),
            UserLogin = pr.Text("user", "login"),
            UserType = pr.Text("user", "type"),
        };
    }

    /// <summary>An event's <c>merge_group</c>.</summary>
    /// <param name="BaseSha"><c>base_sha</c>.</param>
    /// <param name="BaseRef"><c>base_ref</c>, a full ref.</param>
    internal sealed record EventMergeGroup(string? BaseSha, string? BaseRef);

    /// <summary>An event's <c>workflow_run</c>.</summary>
    internal sealed record EventWorkflowRun
    {
        /// <summary><c>event</c>: what triggered that run.</summary>
        public string? Event { get; init; }

        /// <summary><c>head_sha</c>.</summary>
        public string? HeadSha { get; init; }

        /// <summary><c>head_repository.full_name</c>.</summary>
        public string? HeadRepository { get; init; }

        /// <summary>Whether <c>head_repository</c> is <c>null</c>: the fork was deleted.</summary>
        public bool HeadRepositoryDeleted { get; init; }

        /// <summary><c>repository.full_name</c>.</summary>
        public string? Repository { get; init; }

        /// <summary><c>pull_requests</c>: each entry's number, base ref and head ref.</summary>
        public IReadOnlyList<EventRunPullRequest> PullRequests { get; init; } = [];

        internal static EventWorkflowRun From(JsonElement run) => new()
        {
            Event = run.Text("event"),
            HeadSha = run.Text("head_sha"),
            HeadRepository = run.Text("head_repository", "full_name"),
            HeadRepositoryDeleted = run.TryGetProperty("head_repository", out JsonElement head)
                && head.ValueKind == JsonValueKind.Null,
            Repository = run.Text("repository", "full_name"),
            PullRequests = run.TryGetProperty("pull_requests", out JsonElement prs) && prs.ValueKind == JsonValueKind.Array
                ? [.. prs.EnumerateArray().Select(pr => new EventRunPullRequest(
                    pr.Text("number"), pr.Text("base", "ref"), pr.Text("head", "ref")))]
                : [],
        };
    }

    /// <summary>One entry of <c>workflow_run.pull_requests</c>.</summary>
    /// <param name="Number"><c>number</c>, as written.</param>
    /// <param name="BaseRef"><c>base.ref</c>.</param>
    /// <param name="HeadRef"><c>head.ref</c>.</param>
    internal sealed record EventRunPullRequest(string? Number, string? BaseRef, string? HeadRef);
}

/// <summary>Tolerant reads from a payload: a missing or mistyped property is <see langword="null"/>.</summary>
internal static class EventJson
{
    /// <summary>The object at <paramref name="name"/>, or <see langword="null"/>.</summary>
    public static JsonElement? Child(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out JsonElement child)
            && child.ValueKind == JsonValueKind.Object
            ? child
            : null;

    /// <summary>The string or number at a path of property names, as text; else <see langword="null"/>.</summary>
    public static string? Text(this JsonElement element, params ReadOnlySpan<string> path)
    {
        JsonElement current = element;
        foreach (string name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
                return null;
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.GetRawText(),
            _ => null,
        };
    }
}
