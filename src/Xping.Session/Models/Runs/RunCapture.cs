// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;

namespace Xping.Session.Models.Runs;

/// <summary>
/// Reads the CI run a session belongs to (Spec 061 §5): provider, run id and run attempt, nothing
/// else. The SDK and the CLI's provider readers both call it, so their sessions select by the same
/// values (Spec 022 §7.1) by construction.
/// </summary>
public static class RunCapture
{
    /// <summary>Reads the run of <paramref name="provider"/> from its variables.</summary>
    /// <param name="provider">The detected provider; <see langword="null"/> outside CI.</param>
    /// <param name="variables">Reads one environment variable; <see langword="null"/> when unset.</param>
    /// <returns>
    /// The run with only <see cref="RunContext.Provider"/>, <see cref="RunContext.RunId"/> and
    /// <see cref="RunContext.RunAttempt"/> set; <see langword="null"/> for a <see langword="null"/> provider.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="variables"/> is <see langword="null"/>.</exception>
    public static RunContext? Capture(CiProvider? provider, Func<string, string?> variables)
    {
        if (variables is null)
            throw new ArgumentNullException(nameof(variables));
        if (provider is not { } known)
            return null;

        return new RunContext
        {
            Provider = known,
            RunId = Trimmed(variables(RunIdVariable(known))),
            RunAttempt = known == CiProvider.GitHub ? Attempt(variables("GITHUB_RUN_ATTEMPT")) : null,
        };
    }

    /// <summary>The variable holding a provider's run id.</summary>
    /// <param name="provider">The provider.</param>
    /// <returns><c>GITHUB_RUN_ID</c>, <c>CI_PIPELINE_ID</c> or <c>BUILD_BUILDID</c>.</returns>
    internal static string RunIdVariable(CiProvider provider) => provider switch
    {
        CiProvider.GitHub => "GITHUB_RUN_ID",
        CiProvider.GitLab => "CI_PIPELINE_ID",
        CiProvider.AzureDevOps => "BUILD_BUILDID",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Not a CI provider."),
    };

    private static string? Trimmed(string? value)
    {
        string? trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static int? Attempt(string? value) =>
        int.TryParse(Trimmed(value), NumberStyles.None, CultureInfo.InvariantCulture, out int attempt) && attempt >= 1
            ? attempt
            : null;
}
