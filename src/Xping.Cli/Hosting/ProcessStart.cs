// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;

namespace Xping.Cli.Hosting;

/// <summary>When this process started: a result's <c>timing.startedAt</c> (Spec 038 §4.1, Q24).</summary>
internal static class ProcessStart
{
    /// <summary>The process start time in UTC, or <paramref name="time"/>'s now when the OS won't say.</summary>
    /// <param name="time">The fallback clock.</param>
    /// <returns>The start time.</returns>
    public static DateTimeOffset Read(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        try
        {
            using Process process = Process.GetCurrentProcess();
            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return time.GetUtcNow();
        }
    }
}
