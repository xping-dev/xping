// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Providers.Environment;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitLab;

/// <summary>The GitLab CI adapter (Spec 008 §8).</summary>
public sealed class GitLabAdapter : ICiProviderAdapter
{
    /// <inheritdoc />
    public SessionCiProvider Provider => SessionCiProvider.GitLab;

    /// <inheritdoc />
    public bool IsActive(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return ProviderValues.IsTrue(env, "GITLAB_CI");
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 008 phase 2): the full §4 reader and XPD020.</remarks>
    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);

        var context = new ProviderContext
        {
            Provider = SessionCiProvider.GitLab,
            Event = RunEvent.Other,
            ServerUrl = ProviderValues.HttpUrl(env.GetVariable("CI_SERVER_URL")),
            ApiUrl = ProviderValues.HttpUrl(env.GetVariable("CI_API_V4_URL")),
        };
        return new ProviderContextRead(context, []);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>CI_JOB_TOKEN</c> only reads history: it never pushes or comments. In a pipeline that runs in
    /// a fork it is the fork's, so it reads nothing and is only redacted.
    /// </remarks>
    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);

        string? jobToken = env.GetVariable("CI_JOB_TOKEN");
        bool inFork = InFork(env);
        return new ProviderSecrets(
            Api: ProviderSecrets.Credential(env.GetVariable("XPING_GITLAB_TOKEN")),
            HistoryWriter: ProviderSecrets.Credential(env.GetVariable("XPING_HISTORY_TOKEN")),
            HistoryReader: inFork ? null : ProviderSecrets.Credential(jobToken),
            RedactOnly: inFork && ProviderSecrets.Credential(jobToken) is { } redact ? [redact.Token] : []);
    }

    /// <inheritdoc />
    /// <remarks>Everything Xping reads on GitLab is in the environment (Spec 008 §6): nothing to look up, for good.</remarks>
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => NoProviderApi.Instance;

    // A fork MR pipeline run in the fork: the MR's target project is another one.
    private static bool InFork(IEnvironmentVariableProvider env)
    {
        string? project = env.GetVariable("CI_PROJECT_ID")?.Trim();
        string? target = env.GetVariable("CI_MERGE_REQUEST_PROJECT_ID")?.Trim();
        return !string.IsNullOrEmpty(project) && !string.IsNullOrEmpty(target)
            && !string.Equals(project, target, StringComparison.Ordinal);
    }
}
