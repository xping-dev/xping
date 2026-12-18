// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Providers;

namespace Xping.Cli.Capture;

/// <summary><c>xping capture</c>'s options (Spec 080 §3).</summary>
/// <param name="Command">The test command: everything after <c>--</c>.</param>
/// <param name="Results"><c>--results</c>; empty for the config's.</param>
/// <param name="Env"><c>--env</c>: the matrix leg.</param>
/// <param name="Provider"><c>--provider</c>.</param>
/// <param name="MaxTests"><c>--max-tests</c>: most failed tests re-run.</param>
/// <param name="Reruns"><c>--reruns</c>: re-run attempts.</param>
/// <param name="RerunTimeout"><c>--rerun-timeout</c> in seconds; null for the first run's wall time, at least 60.</param>
internal sealed record CaptureOptions(
    IReadOnlyList<string> Command,
    IReadOnlyList<string> Results,
    string? Env,
    ProviderChoice Provider,
    int MaxTests,
    int Reruns,
    int? RerunTimeout);

/// <summary>What <c>capture</c> runs processes and reads signals with; a test passes fakes.</summary>
/// <param name="Processes">Starts children.</param>
/// <param name="Signals">The signal source; null for the process's own.</param>
/// <param name="Lookup">Finds a program from its name and working directory (Spec 080 §4.2).</param>
/// <param name="NewId">Gives the capture and its sessions their ids.</param>
/// <param name="TempRoot">Where the temp folder goes: the system temp folder.</param>
/// <param name="FileClock">
/// The file system's clock, for "written during a run" (§2). Not the command's clock: file times
/// come from the real one.
/// </param>
internal sealed record CaptureServices(
    IChildProcessStarter Processes,
    ICaptureSignals? Signals,
    Func<string, string, ProgramLookupResult> Lookup,
    Func<Guid> NewId,
    string TempRoot,
    Func<DateTime> FileClock)
{
    /// <summary>Real processes, the process's signals, <c>PATH</c>, the system temp folder.</summary>
    public static CaptureServices Default { get; } = new(
        new SystemChildProcesses(),
        Signals: null,
        (name, directory) => ProgramLookup.Find(
            name,
            directory,
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATHEXT"),
            OperatingSystem.IsWindows()),
        Guid.NewGuid,
        Path.GetTempPath(),
        () => DateTime.UtcNow);

    /// <summary>The signal source to use.</summary>
    /// <param name="cancelKeys">The process's Ctrl+C handler.</param>
    /// <returns>The fake, or the process's signals.</returns>
    public ICaptureSignals SignalsFor(CancelKeyHandler? cancelKeys) => Signals ?? new SystemCaptureSignals(cancelKeys);
}
