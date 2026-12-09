// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Providers.Backfill;
using Xping.Providers.Comments;
using Xping.Providers.Environment;
using Xping.Providers.Summary;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers;

/// <summary>One CI provider (§8): whether it is active, its context, its secrets and its API.</summary>
/// <remarks>
/// Spec 008's members, the comment client (Spec 035), the summary target (Spec 036) and the history
/// remote (Spec 026), the backfill source (Spec 052 §7).
/// </remarks>
public interface ICiProviderAdapter
{
    /// <summary>The provider this adapter handles.</summary>
    SessionCiProvider Provider { get; }

    /// <summary>Whether the job runs on this provider, from its marker variable only (§4, "active when").</summary>
    /// <param name="env">The environment.</param>
    /// <returns><see langword="true"/> when the marker is set.</returns>
    bool IsActive(IEnvironmentVariableProvider env);

    /// <summary>
    /// Reads the context. Pure: no network, no git. Missing or malformed values read as
    /// <see langword="null"/> with XPD020; the context is still a CI context.
    /// </summary>
    /// <param name="env">The environment.</param>
    /// <returns>The context, without capabilities, and its diagnostics.</returns>
    ProviderContextRead ReadContext(IEnvironmentVariableProvider env);

    /// <summary>Reads the credentials (§7). They never enter the context.</summary>
    /// <param name="env">The environment.</param>
    /// <returns>The secrets.</returns>
    ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env);

    /// <summary>Creates the API for a context (§6).</summary>
    /// <param name="context">The context; lookups read what they match on from it.</param>
    /// <param name="secrets">The credentials.</param>
    /// <param name="http">The CLI's one client, which doesn't follow redirects.</param>
    /// <returns>The API; <see cref="NoProviderApi"/> where lookups aren't built.</returns>
    IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http);

    /// <summary>Creates the PR comment client (Spec 035 §10). Creating it makes no call.</summary>
    /// <param name="http">The CLI's one client, which doesn't follow redirects.</param>
    /// <param name="time">The clock a rate limit's reset time is measured with.</param>
    /// <returns>The client.</returns>
    IVcsProvider CreateCommentClient(HttpClient http, TimeProvider time);

    /// <summary>Where the CI summary goes (Spec 036 §4). Pure: env and the process ID, no file access.</summary>
    /// <param name="env">The environment.</param>
    /// <param name="processId">The CLI's process ID, which keeps two steps' files apart where a provider needs it.</param>
    /// <returns>The target, or <see cref="NoSummaryTarget"/> naming the variable.</returns>
    SummaryTarget ReadSummaryTarget(IEnvironmentVariableProvider env, int processId);

    /// <summary>
    /// Where history lives (Spec 026 §3.1): the repository the context names, never the checkout's
    /// <c>origin</c>, with the read and writer credentials in this provider's form (§4.2). Pure.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="secrets">The credentials.</param>
    /// <returns>The remote, or why there is none (XPD042).</returns>
    HistoryRemoteResult HistoryRemote(ProviderContext context, ProviderSecrets secrets);

    /// <summary>Creates the backfill source (Spec 052 §7.1). Creating it makes no call.</summary>
    /// <param name="context">The context; the source lists the repository it names, on its <c>ApiUrl</c>.</param>
    /// <param name="secrets">The credentials; the source uses <see cref="ProviderSecrets.Api"/>.</param>
    /// <param name="http">The backfill client (Spec 052 §7.4), which doesn't follow redirects.</param>
    /// <param name="time">The clock a rate limit's reset is waited on.</param>
    /// <param name="options">The source options (Spec 052 §3).</param>
    /// <returns>The source, or why there is none (XPD079).</returns>
    BackfillSourceResult CreateBackfillSource(
        ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options);
}

/// <summary>A context as read, and what was noticed reading it.</summary>
/// <param name="Context">The context.</param>
/// <param name="Diagnostics">At most one XPD020, listing the variables (never their values).</param>
public sealed record ProviderContextRead(ProviderContext Context, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// The credentials a provider's job holds (§7). Registered with redaction the moment they are read.
/// </summary>
/// <param name="Api">The provider API token, for lookups and comments.</param>
/// <param name="HistoryWriter">The token that pushes the history branch. Never falls back to <paramref name="Api"/>.</param>
/// <param name="HistoryReader">The token that reads the history branch (Spec 026 §4.1).</param>
/// <param name="RedactOnly">Values Xping never uses but that are set in the job and could reach a log.</param>
public sealed record ProviderSecrets(
    VcsCredential? Api,
    VcsCredential? HistoryWriter,
    VcsCredential? HistoryReader,
    IReadOnlyList<string> RedactOnly)
{
    /// <summary>No credential.</summary>
    public static ProviderSecrets None { get; } = new(null, null, null, []);

    /// <summary>Every value to scrub from output: each credential's token and <see cref="RedactOnly"/>.</summary>
    public IEnumerable<string> All =>
        new[] { Api?.Token, HistoryWriter?.Token, HistoryReader?.Token }
            .OfType<string>()
            .Concat(RedactOnly)
            .Distinct(StringComparer.Ordinal);

    /// <summary>Which credentials are set, for the context.</summary>
    public TokenPresence Presence => new(Api is not null, HistoryWriter is not null);

    // The tokens never reach a log line through a record ToString.
    /// <inheritdoc />
    public override string ToString() =>
        $"ProviderSecrets {{ Api = {Mark(Api)}, HistoryWriter = {Mark(HistoryWriter)}, HistoryReader = {Mark(HistoryReader)}, RedactOnly = [{RedactOnly.Count} redacted] }}";

    /// <summary>A credential from a variable's value; <see langword="null"/> when unset or blank.</summary>
    /// <param name="value">The variable's value.</param>
    /// <returns>The credential.</returns>
    public static VcsCredential? Credential(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : new VcsCredential(value.Trim());

    private static string Mark(VcsCredential? credential) => credential is null ? "absent" : "[redacted]";
}
