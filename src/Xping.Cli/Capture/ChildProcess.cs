// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Xping.Cli.Capture;

/// <summary>Starts the processes <c>capture</c> runs; a test passes a fake.</summary>
internal interface IChildProcessStarter
{
    /// <summary>Starts a process. No shell, inherited stdout and stderr, same environment.</summary>
    /// <param name="start">What to start.</param>
    /// <returns>The running process.</returns>
    /// <exception cref="ChildStartException">It couldn't be started.</exception>
    IChildProcess Start(ChildStart start);
}

/// <summary>What to start.</summary>
/// <param name="Program">The resolved program.</param>
/// <param name="Arguments">Its arguments, passed one by one.</param>
/// <param name="WorkingDirectory">The directory it runs in.</param>
/// <param name="EmptyStdin">Whether stdin is empty instead of inherited (re-runs never wait for input).</param>
internal sealed record ChildStart(string Program, IReadOnlyList<string> Arguments, string WorkingDirectory, bool EmptyStdin);

/// <summary>A running child.</summary>
internal interface IChildProcess : IDisposable
{
    /// <summary>Waits for it to exit.</summary>
    /// <param name="cancellationToken">Stops waiting; the process keeps running.</param>
    /// <returns>Its exit code: 128 + n when signal n killed it (Unix).</returns>
    Task<int> WaitAsync(CancellationToken cancellationToken);

    /// <summary>Sends a POSIX signal to it (Unix only).</summary>
    /// <param name="signal">The signal number.</param>
    void Signal(int signal);

    /// <summary>Kills it and every process it started.</summary>
    void KillTree();
}

/// <summary>A child couldn't be started.</summary>
internal sealed class ChildStartException : Exception
{
    public ChildStartException()
    {
    }

    public ChildStartException(string message)
        : base(message)
    {
    }

    public ChildStartException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>Real processes.</summary>
internal sealed class SystemChildProcesses : IChildProcessStarter
{
    public IChildProcess Start(ChildStart start)
    {
        ArgumentNullException.ThrowIfNull(start);
        ProcessStartInfo info = new(start.Program)
        {
            UseShellExecute = false,
            WorkingDirectory = start.WorkingDirectory,
            RedirectStandardInput = start.EmptyStdin,
        };
        foreach (string argument in start.Arguments)
            info.ArgumentList.Add(argument);

        Process? process = new() { StartInfo = info };
        try
        {
            process.Start();
            if (start.EmptyStdin)
                process.StandardInput.Close();
            SystemChild child = new(process);
            process = null;
            return child;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            throw new ChildStartException(ex.Message, ex);
        }
        finally
        {
            process?.Dispose();
        }
    }

    private sealed class SystemChild(Process process) : IChildProcess
    {
        public async Task<int> WaitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode;
        }

        public void Signal(int signal)
        {
            try
            {
                if (!OperatingSystem.IsWindows() && !process.HasExited)
                    _ = PosixNative.Kill(process.Id, signal);
            }
            catch (InvalidOperationException)
            {
                // Not started or already gone: nothing to signal.
            }
        }

        public void KillTree()
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It exited meanwhile.
            }
            catch (Exception e) when (e is AggregateException or System.ComponentModel.Win32Exception)
            {
                // Some descendant couldn't be killed (it exited during the walk, or belongs to another
                // user). The caller waits for the child, so make sure the child itself goes.
                KillChildOnly();
            }
        }

        private void KillChildOnly()
        {
            try
            {
                process.Kill();
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Gone already, or not ours to kill: the wait ends when it does.
            }
        }

        public void Dispose() => process.Dispose();
    }
}

/// <summary>The few libc calls signal forwarding needs (Unix).</summary>
internal static partial class PosixNative
{
    private const int ReadOnly = 0;

    /// <summary>Whether this process is in the foreground process group of its controlling terminal.</summary>
    /// <returns>False without a terminal.</returns>
    public static bool InForeground()
    {
        if (OperatingSystem.IsWindows())
            return false;

        int tty = Open("/dev/tty", ReadOnly);
        if (tty < 0)
            return false;
        try
        {
            int foreground = TcGetPgrp(tty);
            return foreground >= 0 && foreground == GetPgrp();
        }
        finally
        {
            _ = Close(tty);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    internal static partial int Kill(int pid, int signal);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "getpgrp")]
    private static partial int GetPgrp();

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "tcgetpgrp", SetLastError = true)]
    private static partial int TcGetPgrp(int fd);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    private static partial int Close(int fd);
}
