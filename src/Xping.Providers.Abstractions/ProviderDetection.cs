// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Providers.Environment;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers;

/// <summary>The <c>--provider</c> choice (§8).</summary>
public enum ProviderChoice
{
    /// <summary>The one active adapter; none is local, several is XPD019.</summary>
    Auto,

    /// <summary>No context: the command's local path.</summary>
    None,

    /// <summary>GitHub Actions, active or not.</summary>
    GitHub,

    /// <summary>GitLab CI, active or not.</summary>
    GitLab,

    /// <summary>Azure Pipelines, active or not.</summary>
    AzureDevOps,
}

/// <summary>Which adapter a command uses, and the context it read.</summary>
/// <param name="Adapter">The adapter; <see langword="null"/> when there is no context.</param>
/// <param name="Context">The context as read, without capabilities; <see langword="null"/> for a local run or an ambiguous one.</param>
/// <param name="Diagnostics">XPD019 when ambiguous, else the reader's XPD020.</param>
public sealed record ProviderDetectionResult(
    ICiProviderAdapter? Adapter,
    ProviderContext? Context,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Whether detection failed: several providers were active with <see cref="ProviderChoice.Auto"/>.</summary>
    public bool IsAmbiguous => Diagnostics.Any(d => d.Code == DiagnosticCodes.ProviderAmbiguous);
}

/// <summary>Picks the adapter for a command (§8).</summary>
public static class ProviderDetection
{
    /// <summary>Picks the adapter and reads its context.</summary>
    /// <param name="env">The environment.</param>
    /// <param name="adapters">The registered adapters.</param>
    /// <param name="choice">The <c>--provider</c> value.</param>
    /// <returns>The result. A missing value never makes a CI run local: it is XPD020 on the context.</returns>
    /// <exception cref="ArgumentException">A named provider has no adapter.</exception>
    public static ProviderDetectionResult Detect(
        IEnvironmentVariableProvider env, IReadOnlyList<ICiProviderAdapter> adapters, ProviderChoice choice)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(adapters);

        switch (choice)
        {
            case ProviderChoice.None:
                return Local();

            case ProviderChoice.Auto:
                List<ICiProviderAdapter> active = [.. adapters.Where(a => a.IsActive(env))];
                return active.Count switch
                {
                    0 => Local(),
                    1 => Read(active[0], env),
                    _ => new ProviderDetectionResult(null, null, [Ambiguous(active)]),
                };

            default:
                // Named: skips the marker, for containers that pass only some variables.
                SessionCiProvider provider = Named(choice);
                ICiProviderAdapter adapter = adapters.FirstOrDefault(a => a.Provider == provider)
                    ?? throw new ArgumentException($"No adapter is registered for {DisplayName(provider)}.", nameof(adapters));
                return Read(adapter, env);
        }
    }

    /// <summary>The provider's name as users know it.</summary>
    /// <param name="provider">The provider.</param>
    /// <returns><c>GitHub</c>, <c>GitLab</c> or <c>Azure DevOps</c>.</returns>
    public static string DisplayName(SessionCiProvider provider) => provider switch
    {
        SessionCiProvider.GitHub => "GitHub",
        SessionCiProvider.GitLab => "GitLab",
        SessionCiProvider.AzureDevOps => "Azure DevOps",
        _ => provider.ToString(),
    };

    private static ProviderDetectionResult Local() => new(null, null, []);

    private static ProviderDetectionResult Read(ICiProviderAdapter adapter, IEnvironmentVariableProvider env)
    {
        ProviderContextRead read = adapter.ReadContext(env);
        return new ProviderDetectionResult(adapter, read.Context, read.Diagnostics);
    }

    private static Diagnostic Ambiguous(IEnumerable<ICiProviderAdapter> active) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.ProviderAmbiguous,
            $"several CI providers detected ({string.Join(", ", active.Select(a => DisplayName(a.Provider)))}); pass --provider");

    private static SessionCiProvider Named(ProviderChoice choice) => choice switch
    {
        ProviderChoice.GitHub => SessionCiProvider.GitHub,
        ProviderChoice.GitLab => SessionCiProvider.GitLab,
        ProviderChoice.AzureDevOps => SessionCiProvider.AzureDevOps,
        _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "Not a provider choice."),
    };
}
