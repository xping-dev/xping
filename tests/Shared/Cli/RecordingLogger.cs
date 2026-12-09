// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Xping.Testing.Cli;

/// <summary>
/// A logger on at every level that formats each message and keeps it. The CLI builds its verbose
/// lines only when a logger is on (CA1873), so a silent test logger would leave that code unrun:
/// the formatting, and the scrubbing of exception text, are run by every test that uses this.
/// Linked into the two CLI test projects.
/// </summary>
internal sealed class RecordingLogger : ILogger, ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    /// <summary>Every message logged, in order.</summary>
    public IReadOnlyList<string> Lines => [.. _lines];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _lines.Enqueue(formatter(state, exception));
    }

    public ILogger CreateLogger(string categoryName) => this;

    public void Dispose()
    {
    }
}
