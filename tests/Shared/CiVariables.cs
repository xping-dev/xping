// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Testing;

/// <summary>
/// The variables a CI provider sets (Spec 008 §13). A child process started by a test loses every
/// inherited one, so Xping's own CI (GitHub Actions) and a laptop run the same tests the same way.
/// Kept in tests: <c>Xping.Providers.Abstractions</c> holds no provider variable names.
/// </summary>
internal static class CiVariables
{
    /// <summary>Name prefixes that mark a CI or Xping variable. <c>TF_BUILD</c> is a whole name.</summary>
    public static IReadOnlyList<string> Prefixes { get; } =
        ["GITHUB_", "RUNNER_", "GITLAB_", "CI_", "TF_BUILD", "SYSTEM_", "BUILD_", "AGENT_", "XPING_"];

    /// <summary>Whole names outside the prefixes.</summary>
    public static IReadOnlyList<string> Names { get; } = ["CI", "ImageOS"];

    /// <summary>Whether <paramref name="name"/> is a CI or Xping variable.</summary>
    /// <param name="name">A variable name.</param>
    /// <returns><see langword="true"/> when a child process must not inherit it.</returns>
    public static bool IsCiVariable(string name) =>
        Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        || Names.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Removes every CI and Xping variable from <paramref name="environment"/>.</summary>
    /// <param name="environment">A child process's environment, as inherited.</param>
    public static void Strip(IDictionary<string, string?> environment)
    {
        foreach (string name in environment.Keys.Where(IsCiVariable).ToList())
            environment.Remove(name);
    }
}
