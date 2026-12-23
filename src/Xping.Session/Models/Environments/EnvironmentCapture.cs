// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Session.Models.Runs;

namespace Xping.Session.Models.Environments;

/// <summary>
/// Captures the environment a session runs in (Spec 024 §3–§5). The SDK, <c>capture</c> and the
/// CLI's provider readers all call it, so every writer in one job builds the same key from the same
/// variables.
/// </summary>
/// <remarks>
/// Every key part comes from provider variables where the provider has them, the process
/// (<see cref="HostFacts"/>) otherwise; never from a provider API. Variable names marked † in the
/// spec are unverified until the provider specs record fixtures; a wrong name reads as
/// absent, which only makes the key coarser.
/// </remarks>
public static class EnvironmentCapture
{
    private const string AzureDefaultStage = "__default";
    private const string WorkflowsDirectory = ".github/workflows/";

    /// <summary>Captures the environment of this job.</summary>
    /// <param name="provider">
    /// The provider: the CLI's choice (Spec 008 §8) or, in the SDK, <see cref="DetectProvider"/>'s.
    /// <see langword="null"/>: no CI, and only host facts are used.
    /// </param>
    /// <param name="variables">Reads one environment variable; <see langword="null"/> when unset.</param>
    /// <param name="host">The process's facts.</param>
    /// <returns>The environment, with its key built.</returns>
    public static SessionEnvironment Capture(CiProvider? provider, Func<string, string?> variables, HostFacts host)
    {
        if (variables is null)
            throw new ArgumentNullException(nameof(variables));

        return provider is { } known
            ? Build(ReadJob(known, variables), ReadRunner(known, variables), host)
            : Build(null, null, host);
    }

    /// <summary>
    /// Builds the environment from parts already read: provider OS and architecture over the host's,
    /// the CPU count always the host's.
    /// </summary>
    /// <param name="job">The job, from <see cref="ReadJob"/>; <see langword="null"/> when unknown.</param>
    /// <param name="runner">The runner, from <see cref="ReadRunner"/>; <see langword="null"/> when unknown.</param>
    /// <param name="host">The process's facts.</param>
    /// <returns>The environment, with its key built (<see cref="EnvironmentKeySource.Auto"/>).</returns>
    public static SessionEnvironment Build(JobIdentity? job, RunnerFacts? runner, HostFacts host)
    {
        if (host is null)
            throw new ArgumentNullException(nameof(host));

        string? jobName = Trimmed(job?.Name);
        string? leg = Trimmed(job?.MatrixLeg);
        JobIdentity? identity = jobName is null && leg is null ? null : new JobIdentity { Name = jobName, MatrixLeg = leg };

        var runnerClass = new RunnerClass
        {
            Os = runner?.Os ?? host.Os,
            Arch = runner?.Arch ?? host.Arch,
            Image = Trimmed(runner?.Image),
            Pool = Trimmed(runner?.Pool),
            Tags = Tags(runner?.Tags),
        };
        var runnerInfo = new RunnerInfo { Name = Trimmed(runner?.Name), Type = runner?.Type, CpuCount = host.CpuCount };

        return new SessionEnvironment
        {
            Key = EnvironmentKey.Build(runnerClass, identity),
            KeySource = EnvironmentKeySource.Auto,
            RunnerClass = runnerClass is { Os: null, Arch: null, Image: null, Pool: null, Tags: null } ? null : runnerClass,
            Job = identity,
            Runner = runnerInfo is { Name: null, Type: null, CpuCount: null } ? null : runnerInfo,
        };
    }

    /// <summary>
    /// The SDK's provider: the one whose marker variable (Spec 008 §4) is <c>true</c>. None or
    /// several: <see langword="null"/>.
    /// </summary>
    /// <param name="variables">Reads one environment variable; <see langword="null"/> when unset.</param>
    /// <returns>The provider, or <see langword="null"/>.</returns>
    public static CiProvider? DetectProvider(Func<string, string?> variables)
    {
        if (variables is null)
            throw new ArgumentNullException(nameof(variables));

        CiProvider? found = null;
        foreach ((CiProvider provider, string marker) in Markers)
        {
            if (!string.Equals(Trimmed(variables(marker)), "true", StringComparison.OrdinalIgnoreCase))
                continue;
            if (found is not null)
                return null;
            found = provider;
        }

        return found;
    }

    /// <summary>Reads the job name and matrix leg (§5). Pure; no host facts.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="variables">Reads one environment variable; <see langword="null"/> when unset.</param>
    /// <returns>The job; <see langword="null"/> when neither name nor leg is known.</returns>
    public static JobIdentity? ReadJob(CiProvider provider, Func<string, string?> variables)
    {
        if (variables is null)
            throw new ArgumentNullException(nameof(variables));

        JobIdentity job = provider switch
        {
            CiProvider.GitHub => GitHubJob(variables),
            CiProvider.GitLab => GitLabJob(
                Trimmed(variables("CI_JOB_NAME")), Trimmed(variables("CI_NODE_INDEX")), Trimmed(variables("CI_NODE_TOTAL"))),
            CiProvider.AzureDevOps => AzureJob(variables),
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Not a CI provider."),
        };
        return job.Name is null && job.MatrixLeg is null ? null : job;
    }

    /// <summary>Reads what the provider's variables say about the runner (§4.2). Pure; no host facts.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="variables">Reads one environment variable; <see langword="null"/> when unset.</param>
    /// <returns>The runner; <see cref="RunnerFacts.Unknown"/> parts where the provider has no variable.</returns>
    public static RunnerFacts ReadRunner(CiProvider provider, Func<string, string?> variables)
    {
        if (variables is null)
            throw new ArgumentNullException(nameof(variables));

        string? Text(string name) => Trimmed(variables(name));

        return provider switch
        {
            CiProvider.GitHub => new RunnerFacts(
                Os: Text("RUNNER_OS") switch
                {
                    "Linux" => RunnerOs.Linux,
                    "Windows" => RunnerOs.Windows,
                    "macOS" => RunnerOs.MacOS,
                    _ => null,
                },
                Arch: Arch(Text("RUNNER_ARCH")),
                Image: Text("ImageOS"),
                Pool: null,
                Tags: null,
                Type: Text("RUNNER_ENVIRONMENT") switch
                {
                    "github-hosted" => RunnerType.Hosted,
                    "self-hosted" => RunnerType.SelfHosted,
                    _ => null,
                },
                Name: Text("RUNNER_NAME")),

            // OS and architecture come from the process: CI_RUNNER_EXECUTABLE_ARCH is the runner
            // manager's, and Kubernetes or autoscaling executors run jobs on other nodes.
            CiProvider.GitLab => RunnerFacts.Unknown with
            {
                Tags = ParseTags(Text("CI_RUNNER_TAGS")),
                Name = Text("CI_RUNNER_DESCRIPTION"),
            },

            // No variable holds the pool (Spec 048 §3.3), and the key never depends on the API.
            CiProvider.AzureDevOps => RunnerFacts.Unknown with
            {
                Os = Text("AGENT_OS") switch
                {
                    "Linux" => RunnerOs.Linux,
                    "Windows_NT" => RunnerOs.Windows,
                    "Darwin" => RunnerOs.MacOS,
                    _ => null,
                },
                Arch = Arch(Text("AGENT_OSARCHITECTURE")),

                // Microsoft-hosted agents only.
                Image = Text("ImageOS"),

                // Undocumented; the agent sets it on both kinds (Spec 048 §3.3).
                Type = Text("AGENT_ISSELFHOSTED") switch
                {
                    "0" => RunnerType.Hosted,
                    "1" => RunnerType.SelfHosted,
                    _ => null,
                },
                Name = Text("AGENT_NAME"),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Not a CI provider."),
        };
    }

    /// <summary>
    /// The runner tags of <c>CI_RUNNER_TAGS</c>, a JSON array: sorted ordinal, duplicates, blanks
    /// and non-strings dropped. <see langword="null"/> when unset, empty or not a JSON array.
    /// </summary>
    /// <param name="json">The variable's value.</param>
    /// <returns>The tags.</returns>
    internal static IReadOnlyList<string>? ParseTags(string? json)
    {
        if (Trimmed(json) is not { } text)
            return null;

        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return null;

            return Tags(document.RootElement.EnumerateArray()
                .Where(tag => tag.ValueKind == JsonValueKind.String)
                .Select(tag => tag.GetString())
                .ToList());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The workflow file of <c>GITHUB_WORKFLOW_REF</c> (§5.1): <c>owner/repo/.github/workflows/ci.yml@ref</c> → <c>ci.yml</c>.</summary>
    /// <param name="workflowRef">The variable's value.</param>
    /// <returns>The workflow file; <see langword="null"/> when the value has no path.</returns>
    internal static string? WorkflowFile(string? workflowRef)
    {
        string? value = Trimmed(workflowRef);
        if (value is null)
            return null;

        // Branch names may contain '@'; workflow paths don't.
        int at = value.IndexOf('@');
        if (at >= 0)
            value = value.Substring(0, at);

        // owner/repo/
        int slash = value.IndexOf('/');
        slash = slash < 0 ? -1 : value.IndexOf('/', slash + 1);
        if (slash < 0)
            return null;
        value = value.Substring(slash + 1);

        if (value.StartsWith(WorkflowsDirectory, StringComparison.Ordinal))
            value = value.Substring(WorkflowsDirectory.Length);
        return Trimmed(value);
    }

    /// <summary>
    /// Splits <c>CI_JOB_NAME</c> into the job and its matrix leg (§5.2): the <c> i/n</c> shard suffix
    /// of a <c>parallel</c> job is dropped, a <c>[…]</c> suffix is the leg.
    /// </summary>
    internal static JobIdentity GitLabJob(string? jobName, string? nodeIndex, string? nodeTotal)
    {
        string? name = Trimmed(jobName);
        if (name is null)
            return new JobIdentity();

        // Only the exact suffix of this node: a job named "build 1/2" without parallel keeps its name.
        if (Trimmed(nodeIndex) is { } index && Trimmed(nodeTotal) is { } total)
        {
            string shard = " " + index + "/" + total;
            if (name.EndsWith(shard, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - shard.Length).TrimEnd();
        }

        // `rspec: [2.7, mysql]`, the form parallel: matrix writes (†).
        int open = name.LastIndexOf(" [", StringComparison.Ordinal);
        if (name.EndsWith("]", StringComparison.Ordinal) && open > 0)
        {
            string? leg = Trimmed(name.Substring(open + 2, name.Length - open - 3));
            string? job = Trimmed(name.Substring(0, open).TrimEnd(':'));
            return new JobIdentity { Name = job, MatrixLeg = leg };
        }

        return new JobIdentity { Name = name };
    }

    private static readonly (CiProvider Provider, string Marker)[] Markers =
    [
        (CiProvider.GitHub, "GITHUB_ACTIONS"),
        (CiProvider.GitLab, "GITLAB_CI"),
        (CiProvider.AzureDevOps, "TF_BUILD"),
    ];

    // <workflow file>:<job id>; the ref is cut off, so a PR keys like the default branch.
    private static JobIdentity GitHubJob(Func<string, string?> variables)
    {
        string? job = Trimmed(variables("GITHUB_JOB"));

        // Older GitHub Enterprise Server has no GITHUB_WORKFLOW_REF.
        string? workflow = WorkflowFile(variables("GITHUB_WORKFLOW_REF")) ?? Trimmed(variables("GITHUB_WORKFLOW"));
        return new JobIdentity { Name = job is null || workflow is null ? null : workflow + ":" + job };
    }

    // <pipeline>:<stage>:<job>, the default stage left out (Spec 048).
    private static JobIdentity AzureJob(Func<string, string?> variables)
    {
        string? pipeline = Trimmed(variables("BUILD_DEFINITIONNAME"));
        string? stage = Trimmed(variables("SYSTEM_STAGENAME"));
        string? phase = Trimmed(variables("SYSTEM_PHASENAME"));
        string? name = pipeline is null || phase is null
            ? null
            : stage is null or AzureDefaultStage ? pipeline + ":" + phase : pipeline + ":" + stage + ":" + phase;

        // A strategy: matrix leg's name, unless a plain job or a strategy: parallel slice (a shard).
        string? jobName = Trimmed(variables("SYSTEM_JOBNAME"));
        bool plain = jobName is null or AzureDefaultStage || string.Equals(jobName, phase, StringComparison.Ordinal);
        bool slice = int.TryParse(Trimmed(variables("SYSTEM_TOTALJOBSINPHASE")), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int total)
            && total > 1
            && string.Equals(jobName, "Job" + Trimmed(variables("SYSTEM_JOBPOSITIONINPHASE")), StringComparison.Ordinal);
        return new JobIdentity { Name = name, MatrixLeg = plain || slice ? null : jobName };
    }

    private static RunnerArch? Arch(string? value) => value switch
    {
        "X64" => RunnerArch.X64,
        "X86" => RunnerArch.X86,
        "ARM64" => RunnerArch.Arm64,
        "ARM" => RunnerArch.Arm,
        _ => null,
    };

    private static List<string>? Tags(IEnumerable<string?>? tags)
    {
        if (tags is null)
            return null;

        List<string> kept = tags
            .Select(Trimmed)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .OrderBy(tag => tag, StringComparer.Ordinal)
            .ToList();
        return kept.Count == 0 ? null : kept;
    }

    private static string? Trimmed(string? value)
    {
        string? trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
