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
/// The parts are not escaped, so a job named <c>a[b]</c> keys like job <c>a</c> on matrix leg
/// <c>b</c>; TODO(spec 024): make the parts unambiguous.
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
        if (Name(runnerClass?.Os) is { } os)
            runner.Add(os);
        if (Name(runnerClass?.Arch) is { } arch)
            runner.Add(arch);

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
    /// <returns>
    /// The environment with its key rebuilt, or as it was when the key is an override. A blank
    /// override (<c>--env ""</c>) is no override: the key is built instead, since it is never empty.
    /// </returns>
    public static SessionEnvironment Rebuild(SessionEnvironment environment)
    {
        if (environment is null)
            throw new System.ArgumentNullException(nameof(environment));

        if (environment.KeySource == EnvironmentKeySource.Override && !string.IsNullOrWhiteSpace(environment.Key))
            return environment;

        return environment with
        {
            Key = Build(environment.RunnerClass, environment.Job),
            KeySource = EnvironmentKeySource.Auto,
        };
    }

    /// <summary>
    /// Applies <c>--env</c> (Spec 008 §9): sets the matrix leg and builds the key from the
    /// environment's parts, marked as an override. The runner class and job name stay as they are.
    /// </summary>
    /// <param name="environment">The environment.</param>
    /// <param name="envOverride">The <c>--env</c> value. Trimmed; blank is no override.</param>
    /// <returns>The environment with the leg and key set, or as it was when there is no override.</returns>
    /// <remarks>TODO(spec 024): the final key format and the value checks (§7).</remarks>
    public static SessionEnvironment WithOverride(SessionEnvironment environment, string? envOverride)
    {
        if (environment is null)
            throw new System.ArgumentNullException(nameof(environment));

        if (Present(envOverride) is not { } leg)
            return environment;

        JobIdentity job = (environment.Job ?? new JobIdentity()) with { MatrixLeg = leg };
        return environment with
        {
            Job = job,
            Key = Build(environment.RunnerClass, job),
            KeySource = EnvironmentKeySource.Override,
        };
    }

    // The schema's spelling of each value. A value this version doesn't know is left out of the key
    // rather than read as another OS or architecture.
    private static string? Name(RunnerOs? os) => os switch
    {
        RunnerOs.Linux => "linux",
        RunnerOs.Windows => "windows",
        RunnerOs.MacOS => "macos",
        _ => null,
    };

    private static string? Name(RunnerArch? arch) => arch switch
    {
        RunnerArch.X64 => "x64",
        RunnerArch.X86 => "x86",
        RunnerArch.Arm64 => "arm64",
        RunnerArch.Arm => "arm",
        _ => null,
    };

    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
}
