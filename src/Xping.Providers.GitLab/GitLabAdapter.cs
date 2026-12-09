// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Backfill;
using Xping.Providers.Environment;
using Xping.Providers.Summary;
using Xping.Session.Models.Runs;

namespace Xping.Providers.GitLab;

/// <summary>The GitLab CI adapter (Spec 008 §8).</summary>
public sealed class GitLabAdapter : ICiProviderAdapter
{
    /// <inheritdoc />
    public CiProvider Provider => CiProvider.GitLab;

    /// <inheritdoc />
    public bool IsActive(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return new ProviderEnvironment(env).IsTrue("GITLAB_CI");
    }

    /// <inheritdoc />
    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return GitLabContextReader.Read(env);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>CI_JOB_TOKEN</c> only reads history: it never pushes or comments. In a pipeline that runs in
    /// a fork it is the fork's, so it reads nothing and is only redacted.
    /// </remarks>
    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return Secrets(env);
    }

    /// <inheritdoc />
    /// <remarks>Everything Xping reads on GitLab is in the environment (Spec 008 §6): nothing to look up, for good.</remarks>
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => NoProviderApi.Instance;

    /// <inheritdoc />
    public Comments.IVcsProvider CreateCommentClient(HttpClient http, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(time);
        return new GitLabVcsProvider(http, time);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <see cref="CodeQualityFileName"/> in the project directory: artifact paths are relative to it,
    /// so the job declares <c>artifacts:reports:codequality: xping-code-quality.json</c> (Spec 036 §4).
    /// </remarks>
    public SummaryTarget ReadSummaryTarget(IEnvironmentVariableProvider env, int processId) =>
        SummaryTarget.FromVariable(env, "CI_PROJECT_DIR", directory => new CodeQualityFile(Path.Join(directory, CodeQualityFileName)));

    /// <summary>The Code Quality report's file name. Fixed, not an option: the job's artifact declaration names it.</summary>
    public const string CodeQualityFileName = "xping-code-quality.json";

    /// <inheritdoc />
    /// <remarks>
    /// <c>{ServerUrl}/{project path}.git</c>; on an MR pipeline the context's repository is the target
    /// project, so a fork pipeline reads the target's history. The job token reads as
    /// <see cref="JobTokenUser"/>, the writer's access token as <see cref="AccessTokenUser"/>; every
    /// push asks for <c>ci.skip</c>.
    /// </remarks>
    public HistoryRemoteResult HistoryRemote(ProviderContext context, ProviderSecrets secrets)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secrets);
        return HistoryRemotes.OwnerRepository(
            context,
            HistoryRemotes.Basic(JobTokenUser, secrets.HistoryReader),
            HistoryRemotes.Basic(AccessTokenUser, secrets.HistoryWriter),
            [SkipCiPushOption]);
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 054): the GitLab source.</remarks>
    public BackfillSourceResult CreateBackfillSource(
        ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options) =>
        BackfillSourceResult.NotBuilt;

    /// <summary>The Basic user name for <c>CI_JOB_TOKEN</c>: the only one GitLab takes with it (Spec 010 §11.4, P3).</summary>
    public const string JobTokenUser = "gitlab-ci-token";

    /// <summary>The Basic user name for the writer's project access token (Spec 010 §11.4, P3).</summary>
    public const string AccessTokenUser = "oauth2";

    /// <summary>
    /// The push option that stops the history push from starting a pipeline, beside <c>[skip ci]</c>
    /// in the message (Spec 010 §11.3, R2).
    /// </summary>
    public const string SkipCiPushOption = "ci.skip";

    internal static ProviderSecrets Secrets(IEnvironmentVariableProvider env)
    {
        string? jobToken = env.GetVariable("CI_JOB_TOKEN");
        bool inFork = InFork(env);
        return new ProviderSecrets(
            Api: ProviderSecrets.Credential(env.GetVariable("XPING_GITLAB_TOKEN")),
            HistoryWriter: ProviderSecrets.Credential(env.GetVariable("XPING_HISTORY_TOKEN")),
            HistoryReader: inFork ? null : ProviderSecrets.Credential(jobToken),
            RedactOnly: inFork && ProviderSecrets.Credential(jobToken) is { } redact ? [redact.Token] : []);
    }

    /// <summary>A fork MR pipeline run in the fork: the MR's target project is another one.</summary>
    internal static bool InFork(IEnvironmentVariableProvider env)
    {
        string? project = ProviderEnvironment.Trimmed(env.GetVariable("CI_PROJECT_ID"));
        string? target = ProviderEnvironment.Trimmed(env.GetVariable("CI_MERGE_REQUEST_PROJECT_ID"));
        return project is not null && target is not null && !string.Equals(project, target, StringComparison.Ordinal);
    }
}
