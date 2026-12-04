// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Serialization;

namespace Xping.Session.Models.Environments;

/// <summary>
/// The environment a session ran in (Spec 001 §3.3). History is grouped by <see cref="Key"/>.
/// </summary>
public sealed record SessionEnvironment
{
    /// <summary>The value <see cref="Key"/> takes when no part of it is known.</summary>
    public const string DefaultKey = "default";

    /// <summary>
    /// The environment key (Spec 024 §6). Built once when the environment is captured, stored, and
    /// never recomputed when read: readers compare it ordinally and never split it. Never empty.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>Whether <see cref="Key"/> was built or set by the user.</summary>
    public required EnvironmentKeySource KeySource { get; init; }

    /// <summary>The kind of runner. Part of the key, except its tags.</summary>
    public RunnerClass? RunnerClass { get; init; }

    /// <summary>The CI job. Part of the key.</summary>
    public JobIdentity? Job { get; init; }

    /// <summary>The runner itself. Information only, not part of the key.</summary>
    public RunnerInfo? Runner { get; init; }
}

/// <summary>Where an environment key came from.</summary>
public enum EnvironmentKeySource
{
    /// <summary>Built from the environment. Also how an unknown value is read.</summary>
    Auto,

    /// <summary>The user named the matrix leg with <c>--env</c> (Spec 024 §7). Kept as it is.</summary>
    Override,
}

/// <summary>The kind of runner a job ran on. Part of the environment key, except <see cref="Tags"/>.</summary>
public sealed record RunnerClass
{
    /// <summary>The operating system.</summary>
    public RunnerOs? Os { get; init; }

    /// <summary>The processor architecture.</summary>
    public RunnerArch? Arch { get; init; }

    /// <summary>The hosted image, e.g. <c>ubuntu24</c> (GitHub <c>ImageOS</c>).</summary>
    public string? Image { get; init; }

    /// <summary>The Azure DevOps agent pool.</summary>
    public string? Pool { get; init; }

    /// <summary>
    /// GitLab runner tags, sorted ordinal. Information only, not part of the key: they are the tags of
    /// the runner that took the job, not the ones the job asked for (Spec 024 §4.2).
    /// </summary>
    public IReadOnlyList<string>? Tags { get; init; }
}

/// <summary>A runner operating system.</summary>
public enum RunnerOs
{
    /// <summary>Linux.</summary>
    Linux,

    /// <summary>Windows.</summary>
    Windows,

    /// <summary>macOS.</summary>
    [JsonStringEnumMemberName("macos")]
    MacOS,
}

/// <summary>A runner processor architecture.</summary>
public enum RunnerArch
{
    /// <summary>64-bit x86.</summary>
    X64,

    /// <summary>32-bit x86.</summary>
    X86,

    /// <summary>64-bit ARM.</summary>
    Arm64,

    /// <summary>32-bit ARM.</summary>
    Arm,
}

/// <summary>The CI job a session ran in. Part of the environment key.</summary>
public sealed record JobIdentity
{
    /// <summary>The job name.</summary>
    public string? Name { get; init; }

    /// <summary>The matrix leg, when the job is one leg of a matrix.</summary>
    public string? MatrixLeg { get; init; }
}

/// <summary>The runner a job ran on. Information only, not part of the environment key.</summary>
public sealed record RunnerInfo
{
    /// <summary>The runner's name. Sensitive: dropped from anything that leaves the machine.</summary>
    public string? Name { get; init; }

    /// <summary>Whether the runner is hosted by the provider.</summary>
    public RunnerType? Type { get; init; }

    /// <summary>The number of logical processors, from 1.</summary>
    public int? CpuCount { get; init; }
}

/// <summary>Who hosts a runner.</summary>
public enum RunnerType
{
    /// <summary>Hosted by the CI provider.</summary>
    Hosted,

    /// <summary>Hosted by the customer.</summary>
    SelfHosted,
}
