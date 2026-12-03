// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.InteropServices;
using Xping.Session.Models.Environments;

namespace Xping.Providers;

/// <summary>
/// What the process knows about the machine (Spec 024 §4.1): the fallback for OS and architecture,
/// and always the source of the CPU count.
/// </summary>
/// <param name="Os">The operating system; <see langword="null"/> when not one the schema names.</param>
/// <param name="Arch">The machine's architecture; <see langword="null"/> when not one the schema names.</param>
/// <param name="CpuCount">The number of logical processors the process may use.</param>
/// <remarks>TODO(spec 024): moves to <c>Xping.Session</c> with <c>EnvironmentCapture</c>.</remarks>
public sealed record HostFacts(RunnerOs? Os, RunnerArch? Arch, int? CpuCount)
{
    /// <summary>The facts of this process.</summary>
    public static HostFacts Current { get; } = new(CurrentOs(), CurrentArch(), System.Environment.ProcessorCount);

    private static RunnerOs? CurrentOs()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return RunnerOs.Linux;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return RunnerOs.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return RunnerOs.MacOS;
        return null;
    }

    // The machine, not how this process was built: an x64 build under emulation still names Arm64.
    private static RunnerArch? CurrentArch() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => RunnerArch.X64,
        Architecture.X86 => RunnerArch.X86,
        Architecture.Arm64 => RunnerArch.Arm64,
        Architecture.Arm => RunnerArch.Arm,
        _ => null,
    };
}
