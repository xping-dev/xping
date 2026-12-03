// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Providers.Environment;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.AzureDevOps;

/// <summary>The Azure Pipelines adapter (Spec 008 §8).</summary>
public sealed class AzureDevOpsAdapter : ICiProviderAdapter
{
    /// <inheritdoc />
    public SessionCiProvider Provider => SessionCiProvider.AzureDevOps;

    /// <inheritdoc />
    public bool IsActive(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return ProviderValues.IsTrue(env, "TF_BUILD");
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 008 phase 2): the full §4 reader and XPD020.</remarks>
    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);

        // The collection URI is both the web root and the API root.
        Uri? collection = ProviderValues.HttpUrl(env.GetVariable("SYSTEM_COLLECTIONURI"));
        var context = new ProviderContext
        {
            Provider = SessionCiProvider.AzureDevOps,
            Event = RunEvent.Other,
            ServerUrl = collection,
            ApiUrl = collection,
        };
        return new ProviderContextRead(context, []);
    }

    /// <inheritdoc />
    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env)
    {
        ArgumentNullException.ThrowIfNull(env);

        string? token = env.GetVariable("SYSTEM_ACCESSTOKEN");
        return new ProviderSecrets(
            Api: ProviderSecrets.Credential(token),
            HistoryWriter: ProviderSecrets.Credential(env.GetVariable("XPING_HISTORY_TOKEN")),
            HistoryReader: ProviderSecrets.Credential(token),
            RedactOnly: []);
    }

    /// <inheritdoc />
    /// <remarks>TODO(spec 048): the Azure DevOps lookups.</remarks>
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => NoProviderApi.Instance;
}
