// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.InteropServices;
using Xping.Cli.Hosting;

namespace Xping.Cli.Capture;

/// <summary>The signals <c>capture</c> takes over while children run (Spec 080 §4.2); a test passes a fake.</summary>
internal interface ICaptureSignals
{
    /// <summary>Handles SIGINT, SIGTERM, SIGHUP and SIGQUIT (Unix), or Ctrl+C and Ctrl+Break (Windows), until disposed.</summary>
    /// <param name="onSignal">Called with the POSIX signal number (2 for Ctrl+C on Windows).</param>
    /// <returns>Restores the default handling.</returns>
    IDisposable Listen(Action<int> onSignal);

    /// <summary>Whether this process is in its terminal's foreground process group, where Ctrl+C already reached the child.</summary>
    /// <returns>False without a terminal, and on Windows.</returns>
    bool InForeground();
}

/// <summary>POSIX signal numbers; the same on Linux and macOS.</summary>
internal static class Signals
{
    public const int Hangup = 1;
    public const int Interrupt = 2;
    public const int Quit = 3;
    public const int Terminate = 15;
}

/// <summary>The process's own signals.</summary>
/// <param name="cancelKeys">The process's Ctrl+C handler, held so it never ends the process; null in process.</param>
internal sealed class SystemCaptureSignals(CancelKeyHandler? cancelKeys) : ICaptureSignals
{
    public IDisposable Listen(Action<int> onSignal)
    {
        ArgumentNullException.ThrowIfNull(onSignal);
        List<IDisposable> registrations = [];
        if (OperatingSystem.IsWindows())
        {
            // Ctrl+C reaches every process on the console, the child included: nothing to forward.
            if (cancelKeys is not null)
                registrations.Add(cancelKeys.Hold(() => onSignal(Signals.Interrupt)));
            return new All(registrations);
        }

        // SIGINT and SIGQUIT also reach Console.CancelKeyPress: hold it, so it keeps the process alive too.
        if (cancelKeys is not null)
            registrations.Add(cancelKeys.Hold(() => { }));
        foreach ((PosixSignal signal, int number) in new[]
        {
            (PosixSignal.SIGINT, Signals.Interrupt),
            (PosixSignal.SIGTERM, Signals.Terminate),
            (PosixSignal.SIGHUP, Signals.Hangup),
            (PosixSignal.SIGQUIT, Signals.Quit),
        })
        {
            registrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                onSignal(number);
            }));
        }

        return new All(registrations);
    }

    public bool InForeground() => PosixNative.InForeground();

    private sealed class All(List<IDisposable> items) : IDisposable
    {
        public void Dispose()
        {
            for (int i = items.Count - 1; i >= 0; i--)
                items[i].Dispose();
        }
    }
}
