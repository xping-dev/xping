// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Generic;

namespace Xping.Session.Models.Environments;

/// <summary>
/// Builds <see cref="SessionEnvironment.Key"/> from the environment's parts (Spec 001 §3.3).
/// </summary>
/// <remarks>
/// TODO(spec 024): the interim rule. Spec 024 defines the real algorithm, including the image, pool
/// and tags. Until then: <c>&lt;os&gt;-&lt;arch&gt;/&lt;job.name&gt;[&lt;job.matrixLeg&gt;]</c>, each
/// part left out when absent, and <see cref="SessionEnvironment.DefaultKey"/> when none is known.
/// </remarks>
public static class EnvironmentKey
{
    /// <summary>Builds the key for an environment.</summary>
    /// <param name="runnerClass">The kind of runner, when known.</param>
    /// <param name="job">The CI job, when known.</param>
    /// <returns>The key. Never empty.</returns>
    public static string Build(RunnerClass? runnerClass, JobIdentity? job)
    {
        var runner = new List<string>(2);
        if (runnerClass?.Os is { } os)
            runner.Add(Name(os));
        if (runnerClass?.Arch is { } arch)
            runner.Add(Name(arch));

        string jobPart = Present(job?.Name) ?? string.Empty;
        if (Present(job?.MatrixLeg) is { } leg)
            jobPart += "[" + leg + "]";

        var parts = new List<string>(2);
        if (runner.Count > 0)
            parts.Add(string.Join("-", runner));
        if (jobPart.Length > 0)
            parts.Add(jobPart);

        return parts.Count == 0 ? SessionEnvironment.DefaultKey : string.Join("/", parts);
    }

    /// <summary>Rebuilds an environment's key from its parts, unless the key is an override.</summary>
    /// <param name="environment">The environment.</param>
    /// <returns>The environment with its key rebuilt, or as it was when the key is an override.</returns>
    public static SessionEnvironment Rebuild(SessionEnvironment environment)
    {
        if (environment is null)
            throw new System.ArgumentNullException(nameof(environment));

        return environment.KeySource == EnvironmentKeySource.Override
            ? environment
            : environment with { Key = Build(environment.RunnerClass, environment.Job) };
    }

    // The schema's spelling of each value.
    private static string Name(RunnerOs os) => os switch
    {
        RunnerOs.Linux => "linux",
        RunnerOs.Windows => "windows",
        _ => "macos",
    };

    private static string Name(RunnerArch arch) => arch switch
    {
        RunnerArch.X64 => "x64",
        RunnerArch.X86 => "x86",
        RunnerArch.Arm64 => "arm64",
        _ => "arm",
    };

    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
}
