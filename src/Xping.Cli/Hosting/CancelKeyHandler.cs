// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Cli.Hosting;

/// <summary>
/// Decides what Ctrl+C does: stop the running command cleanly, or end the process.
/// </summary>
/// <remarks>
/// <para>
/// Only a command that watches its cancellation token can stop cleanly. Such a command enters a
/// cooperative section, and Ctrl+C cancels the token so it stops on its own (<c>check</c> and
/// <c>backfill</c> exit 130 this way, Specs 038 and 052). Swallowing the signal for any other
/// command would leave Ctrl+C doing nothing at all, so for those, and for a second press when a
/// cooperative command does not stop, the process ends.
/// </para>
/// </remarks>
internal sealed class CancelKeyHandler(CancellationTokenSource cancellation)
{
    private int _cooperative;
    private Action? _held;

    /// <summary>
    /// Gets the token cancelled by Ctrl+C while a cooperative command runs.
    /// </summary>
    public CancellationToken Token => cancellation.Token;

    /// <summary>
    /// Marks a command that stops on <see cref="Token"/> as running, until the result is disposed.
    /// </summary>
    /// <returns>Ends the cooperative section.</returns>
    public IDisposable EnterCooperative()
    {
        Interlocked.Increment(ref _cooperative);
        return new Exit(this);
    }

    /// <summary>
    /// Keeps the process alive on every Ctrl+C until the result is disposed, and calls
    /// <paramref name="onPress"/> instead of cancelling (Spec 080 §4.2: <c>capture</c> outlives its
    /// child, and always exits with the child's code).
    /// </summary>
    /// <param name="onPress">Called on each press.</param>
    /// <returns>Ends the hold.</returns>
    public IDisposable Hold(Action onPress)
    {
        ArgumentNullException.ThrowIfNull(onPress);
        Volatile.Write(ref _held, onPress);
        return new Release(this);
    }

    /// <summary>
    /// Handles one Ctrl+C.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> to keep the process alive because the running command will stop on
    /// its own; <see langword="false"/> to let it end.
    /// </returns>
    public bool OnCancelKeyPress()
    {
        if (Volatile.Read(ref _held) is { } held)
        {
            held();
            return true;
        }

        if (Volatile.Read(ref _cooperative) == 0 || cancellation.IsCancellationRequested)
            return false;

        cancellation.Cancel();
        return true;
    }

    private sealed class Release(CancelKeyHandler owner) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref owner._held, null);
    }

    private sealed class Exit(CancelKeyHandler owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                Interlocked.Decrement(ref owner._cooperative);
        }
    }
}
