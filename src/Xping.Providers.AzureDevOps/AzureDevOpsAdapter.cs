// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Providers.Environment;
using Xping.Providers.Summary;
using Xping.Session.Models.Runs;

namespace Xping.Providers.AzureDevOps;

/// <summary>The Azure Pipelines adapter (Spec 008 §8).</summary>
public sealed class AzureDevOpsAdapter : ICiProviderAdapter
{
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
    /// <remarks>TODO(spec 048): the Azure DevOps lookups.</remarks>
    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => NoProviderApi.Instance;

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
