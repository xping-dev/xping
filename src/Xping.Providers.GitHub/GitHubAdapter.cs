// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Environment;
using Xping.Providers.Summary;
using Xping.Session.Models.Runs;

namespace Xping.Providers.GitHub;

/// <summary>The GitHub Actions adapter (Spec 008 §8).</summary>
public sealed class GitHubAdapter : ICiProviderAdapter
{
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
    /// <remarks>TODO(spec 047): the GitHub lookups.</remarks>
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => NoProviderApi.Instance;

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
