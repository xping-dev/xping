// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Runtime.InteropServices;

namespace Xping.Session.Models.Environments;

/// <summary>
/// What the process knows about the machine (Spec 024 §4.1): the fallback for OS and architecture,
/// and always the source of the CPU count.
/// </summary>
/// <param name="Os">The operating system; <see langword="null"/> when not one the schema names.</param>
/// <param name="Arch">The machine's architecture; <see langword="null"/> when not one the schema names.</param>
/// <param name="CpuCount">The number of logical processors the process may use.</param>
public sealed record HostFacts(RunnerOs? Os, RunnerArch? Arch, int? CpuCount)
{
    /// <summary>The facts of this process.</summary>
    public static HostFacts Current { get; } = From(
        RuntimeInformation.IsOSPlatform, RuntimeInformation.OSArchitecture, Environment.ProcessorCount);

    /// <summary>Maps what the runtime reports; a value the schema doesn't name is absent.</summary>
    /// <param name="isOsPlatform">Whether the process runs on a platform.</param>
    /// <param name="osArchitecture">
    /// The machine's architecture, not the process's: an x64 build under emulation still names Arm64.
    /// </param>
    /// <param name="processorCount">The processors the process may use; .NET limits it to a container's CPU quota.</param>
    /// <returns>The facts.</returns>
    internal static HostFacts From(Func<OSPlatform, bool> isOsPlatform, Architecture osArchitecture, int processorCount) =>
        new(OsOf(isOsPlatform), ArchOf(osArchitecture), processorCount >= 1 ? processorCount : null);

    private static RunnerOs? OsOf(Func<OSPlatform, bool> isOsPlatform)
    {
        if (isOsPlatform(OSPlatform.Linux))
            return RunnerOs.Linux;
        if (isOsPlatform(OSPlatform.Windows))
            return RunnerOs.Windows;
        if (isOsPlatform(OSPlatform.OSX))
            return RunnerOs.MacOS;
        return null;
    }

    private static RunnerArch? ArchOf(Architecture architecture) => architecture switch
    {
        Architecture.X64 => RunnerArch.X64,
        Architecture.X86 => RunnerArch.X86,
        Architecture.Arm64 => RunnerArch.Arm64,
        Architecture.Arm => RunnerArch.Arm,
        _ => null,
    };
}
