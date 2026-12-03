// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Providers.Environment;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.GitHub;

/// <summary>The GitHub Actions adapter (Spec 008 §8).</summary>
public sealed class GitHubAdapter : ICiProviderAdapter
{
    /// <inheritdoc />
    public SessionCiProvider Provider => SessionCiProvider.GitHub;

    /// <inheritdoc />
    public bool IsActive(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return ProviderValues.IsTrue(env, "GITHUB_ACTIONS");
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 008 phase 2): the full §4 reader, the event file and XPD020.</remarks>
    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);

        var context = new ProviderContext
        {
            Provider = SessionCiProvider.GitHub,
            Event = RunEvent.Other,
            ServerUrl = ProviderValues.HttpUrl(env.GetVariable("GITHUB_SERVER_URL")),
            ApiUrl = ProviderValues.HttpUrl(env.GetVariable("GITHUB_API_URL")),
        };
        return new ProviderContextRead(context, []);
    }

    /// <inheritdoc />
    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);

        string? token = env.GetVariable("GITHUB_TOKEN");
        return new ProviderSecrets(
            Api: ProviderSecrets.Credential(token),
            HistoryWriter: ProviderSecrets.Credential(env.GetVariable("XPING_HISTORY_TOKEN")),
            HistoryReader: ProviderSecrets.Credential(token),
            RedactOnly: []);
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 047): the GitHub lookups.</remarks>
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => NoProviderApi.Instance;
}
