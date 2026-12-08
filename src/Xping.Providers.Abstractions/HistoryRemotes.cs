// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Git;
using Xping.Providers.Comments;

namespace Xping.Providers;

/// <summary>Where a job's history lives, or why it has none (Spec 026 §3.1).</summary>
/// <param name="Remote">The history repository and its credentials; <see langword="null"/> when there is none.</param>
/// <param name="UnavailableReason">Why there is none, for XPD042; <see langword="null"/> with a remote.</param>
public sealed record HistoryRemoteResult(GitHistoryRemote? Remote, string? UnavailableReason)
{
    /// <summary>A remote.</summary>
    /// <param name="remote">The remote.</param>
    /// <returns>The result.</returns>
    public static HistoryRemoteResult Of(GitHistoryRemote remote)
    {
        ArgumentNullException.ThrowIfNull(remote);
        return new(remote, null);
    }

    /// <summary>No remote.</summary>
    /// <param name="reason">Why, as a clause: "the repository is unknown".</param>
    /// <returns>The result.</returns>
    public static HistoryRemoteResult Unavailable(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        return new(null, reason);
    }
}

/// <summary>What the adapters share in building the history remote (Spec 026 §3.1, §4.2).</summary>
public static class HistoryRemotes
{
    /// <summary>
    /// The GitHub and GitLab form: <c>{ServerUrl}/{Repository}.git</c> (Spec 026 §3.1).
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="read">The read credential; null: anonymous.</param>
    /// <param name="write">The writer credential; null: no writes.</param>
    /// <param name="pushOptions">The push options.</param>
    /// <returns>The remote, or why there is none.</returns>
    public static HistoryRemoteResult OwnerRepository(
        ProviderContext context, GitCredential? read, GitCredential? write, IReadOnlyList<string> pushOptions)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Unknown(context) is { } reason)
            return HistoryRemoteResult.Unavailable(reason);

        return Build(context, context.Repository!.Split('/'), ".git", read, write, pushOptions);
    }

    /// <summary>
    /// The remote at <c>{ServerUrl}/{segments}{suffix}</c>: each segment percent-encoded with RFC 3986
    /// unreserved characters kept, <c>ServerUrl</c> without its trailing <c>/</c> (a <see cref="Uri"/>
    /// prints one). The URL never holds a user name or token.
    /// </summary>
    /// <param name="context">The context: its server URL and repository.</param>
    /// <param name="segments">The path segments after the server URL.</param>
    /// <param name="suffix">Appended to the last segment: <c>.git</c>, or empty.</param>
    /// <param name="read">The read credential; null: anonymous.</param>
    /// <param name="write">The writer credential; null: no writes.</param>
    /// <param name="pushOptions">The push options.</param>
    /// <returns>The remote, or why there is none.</returns>
    public static HistoryRemoteResult Build(
        ProviderContext context,
        IReadOnlyList<string> segments,
        string suffix,
        GitCredential? read,
        GitCredential? write,
        IReadOnlyList<string> pushOptions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(suffix);
        ArgumentNullException.ThrowIfNull(pushOptions);
        if (context.ServerUrl is not { IsAbsoluteUri: true } server)
            return HistoryRemoteResult.Unavailable("the server URL is unknown");

        if (server.Scheme != Uri.UriSchemeHttps && server.Scheme != Uri.UriSchemeHttp)
            return HistoryRemoteResult.Unavailable($"the server URL '{server.GetLeftPart(UriPartial.Authority)}' is not http or https");

        // The URL never carries a credential, and a query or fragment would cut the path off.
        if (server.UserInfo.Length > 0 || server.Query.Length > 0 || server.Fragment.Length > 0)
            return HistoryRemoteResult.Unavailable("the server URL holds a user name, a query or a fragment");

        if (segments.Count == 0 || segments.Any(s => s.Length == 0 || s is "." or ".."))
            return HistoryRemoteResult.Unavailable($"the repository '{context.Repository}' is not a usable path");

        string path = string.Join('/', segments.Select(Uri.EscapeDataString));
        Uri url = new(server.AbsoluteUri.TrimEnd('/') + "/" + path + suffix);
        return HistoryRemoteResult.Of(new GitHistoryRemote(url, read, write, pushOptions));
    }

    /// <summary>
    /// Why a context has no remote whatever its provider: the repository isn't on the provider, or
    /// the server URL or repository is unknown.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Unknown(ProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.RepositoryOnProvider)
            return "the pipeline builds a repository that isn't hosted by the CI provider";
        if (context.ServerUrl is null)
            return "the server URL is unknown";
        if (string.IsNullOrEmpty(context.Repository))
            return "the repository is unknown";
        return null;
    }

    /// <summary>A Basic credential with <paramref name="user"/>; null without a token.</summary>
    /// <param name="user">The provider's user name.</param>
    /// <param name="credential">The token.</param>
    /// <returns>The credential.</returns>
    public static GitCredential? Basic(string user, VcsCredential? credential) =>
        credential is null ? null : GitCredential.Basic(user, credential.Token);
}
