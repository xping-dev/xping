// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Git;
using Xping.Providers.Backfill;
using Xping.Providers.Comments;
using Xping.Providers.Environment;
using Xping.Providers.Summary;
using Xping.Session.Models.Runs;

namespace Xping.Providers.AzureDevOps;

/// <summary>The Azure Pipelines adapter (Spec 008 §8).</summary>
/// <param name="time">The clock the API lookups' waits and time limit use; the system's when <see langword="null"/>.</param>
public sealed class AzureDevOpsAdapter(TimeProvider? time = null) : ICiProviderAdapter
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public CiProvider Provider => CiProvider.AzureDevOps;

    /// <inheritdoc />
    public bool IsActive(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return new ProviderEnvironment(env).IsTrue("TF_BUILD");
    }

    /// <inheritdoc />
    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return AzureDevOpsContextReader.Read(env);
    }

    /// <inheritdoc />
    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return Secrets(env);
    }

    /// <inheritdoc />
    /// <remarks>
    /// None for a repository hosted elsewhere (GitHub, Bitbucket): the Azure DevOps API knows nothing
    /// about it (Spec 048 §7).
    /// </remarks>
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(http);
        return context.RepositoryOnProvider
            ? new AzureDevOpsProviderApi(context, secrets.Api, http, _time)
            : NoProviderApi.Instance;
    }

    /// <inheritdoc />
    public Comments.IVcsProvider CreateCommentClient(HttpClient http, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(time);
        return new AzureDevOpsVcsProvider(http, time);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>xping/&lt;pid&gt;/</c><see cref="SummaryFileName"/> in the agent's temp directory: the process ID
    /// keeps two <c>check</c> steps in one job from overwriting each other's file before the agent
    /// reads it (Spec 036 §4).
    /// </remarks>
    public SummaryTarget ReadSummaryTarget(IEnvironmentVariableProvider env, int processId) =>
        SummaryTarget.FromVariable(
            env,
            "AGENT_TEMPDIRECTORY",
            directory => new UploadedSummaryFile(
                Path.Join(directory, "xping", processId.ToString(CultureInfo.InvariantCulture), SummaryFileName)));

    /// <summary>The summary's file name. The summary tab titles its section with it ("Xping").</summary>
    public const string SummaryFileName = "Xping.md";

    /// <inheritdoc />
    /// <remarks>
    /// <c>{ServerUrl}/{project}/_git/{repo}</c> from exactly three segments of the repository,
    /// <c>org/project/repo</c>. A token in JWT form (<c>SYSTEM_ACCESSTOKEN</c>, an Entra token) goes
    /// as Bearer, a PAT as Basic with an empty user (Spec 026 §4.2).
    /// </remarks>
    public HistoryRemoteResult HistoryRemote(ProviderContext context, ProviderSecrets secrets)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secrets);
        if (HistoryRemotes.Unknown(context) is { } reason)
            return HistoryRemoteResult.Unavailable(reason);

        string[] segments = context.Repository!.Split('/');
        if (segments.Length != 3)
            return HistoryRemoteResult.Unavailable($"the repository '{context.Repository}' is not organization/project/repository");

        // The organization isn't in the URL, so Build never sees it; check it the same way (§3.1).
        if (segments[0] is "" or "." or "..")
            return HistoryRemoteResult.Unavailable($"the repository '{context.Repository}' is not a usable path");

        return HistoryRemotes.Build(
            context, [segments[1], "_git", segments[2]], string.Empty, Credential(secrets.HistoryReader), Credential(secrets.HistoryWriter), []);
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 053): the Azure DevOps source.</remarks>
    public BackfillSourceResult CreateBackfillSource(
        ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options) =>
        BackfillSourceResult.NotBuilt;

    internal static GitCredential? Credential(VcsCredential? credential) =>
        credential is null ? null
        : IsJwt(credential.Token) ? GitCredential.Bearer(credential.Token)
        : GitCredential.Basic(string.Empty, credential.Token);

    /// <summary>Three base64url parts, the first a JSON header (<c>eyJ</c> is <c>{"</c> encoded).</summary>
    internal static bool IsJwt(string token)
    {
        string[] parts = token.Split('.');
        return parts.Length == 3
            && parts[0].StartsWith("eyJ", StringComparison.Ordinal)
            && parts.All(p => p.Length > 0 && p.All(IsBase64Url));
    }

    private static bool IsBase64Url(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    internal static ProviderSecrets Secrets(IEnvironmentVariableProvider env)
    {
        string? token = env.GetVariable("SYSTEM_ACCESSTOKEN");
        return new ProviderSecrets(
            Api: ProviderSecrets.Credential(token),
            HistoryWriter: ProviderSecrets.Credential(env.GetVariable("XPING_HISTORY_TOKEN")),
            HistoryReader: ProviderSecrets.Credential(token),
            RedactOnly: []);
    }
}
