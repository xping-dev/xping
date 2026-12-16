// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Backfill;
using Xping.Providers.Environment;
using Xping.Providers.Summary;
using Xping.Session.Models.Runs;

namespace Xping.Providers.GitHub;

/// <summary>The GitHub Actions adapter (Spec 008 §8).</summary>
/// <param name="time">The clock the API lookups' waits and time limit use; the system's when <see langword="null"/>.</param>
public sealed class GitHubAdapter(TimeProvider? time = null) : ICiProviderAdapter
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public CiProvider Provider => CiProvider.GitHub;

    /// <inheritdoc />
    public bool IsActive(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return new ProviderEnvironment(env).IsTrue("GITHUB_ACTIONS");
    }

    /// <inheritdoc />
    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return GitHubContextReader.Read(env);
    }

    /// <inheritdoc />
    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return Secrets(env);
    }

    /// <inheritdoc />
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(http);
        return new GitHubProviderApi(context, secrets.Api, http, _time);
    }

    /// <inheritdoc />
    public Comments.IVcsProvider CreateCommentClient(HttpClient http, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(time);
        return new GitHubVcsProvider(http, time);
    }

    /// <inheritdoc />
    /// <remarks>The runner's step summary file, appended to (Spec 036 §4).</remarks>
    public SummaryTarget ReadSummaryTarget(IEnvironmentVariableProvider env, int processId) =>
        SummaryTarget.FromVariable(env, "GITHUB_STEP_SUMMARY", path => new StepSummaryFile(path));

    /// <inheritdoc />
    /// <remarks><c>{ServerUrl}/{owner}/{name}.git</c>; both tokens as Basic with <see cref="TokenUser"/>.</remarks>
    public HistoryRemoteResult HistoryRemote(ProviderContext context, ProviderSecrets secrets)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secrets);
        return HistoryRemotes.OwnerRepository(
            context,
            HistoryRemotes.Basic(TokenUser, secrets.HistoryReader),
            HistoryRemotes.Basic(TokenUser, secrets.HistoryWriter),
            []);
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 055): the GitHub source.</remarks>
    public BackfillSourceResult CreateBackfillSource(
        ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options) =>
        BackfillSourceResult.NotBuilt;

    /// <summary>
    /// The Basic user name for the job token and the writer's app installation token over HTTPS;
    /// GitHub refuses them as Bearer (Spec 010 §11.4, P3).
    /// </summary>
    public const string TokenUser = "x-access-token";

    internal static ProviderSecrets Secrets(IEnvironmentVariableProvider env)
    {
        string? token = env.GetVariable("GITHUB_TOKEN");
        return new ProviderSecrets(
            Api: ProviderSecrets.Credential(token),
            HistoryWriter: ProviderSecrets.Credential(env.GetVariable("XPING_HISTORY_TOKEN")),
            HistoryReader: ProviderSecrets.Credential(token),
            RedactOnly: []);
    }
}
