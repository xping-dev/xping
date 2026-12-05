// SPDX-License-Identifier: MIT
// Copyright (c) Xping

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
