// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.History.Git;

/// <summary>Why a history store call failed (Spec 026 §9).</summary>
public enum HistoryStoreFailure
{
    /// <summary>The remote couldn't be reached (network, HTTP 5xx), or a URL rewrite points elsewhere.</summary>
    Unreachable,

    /// <summary>The credential is wrong, expired or lacks rights.</summary>
    AuthenticationFailed,

    /// <summary>A git call ran out of time.</summary>
    Timeout,

    /// <summary>A server rule refused the push (protected branch, ruleset, hook, permissions).</summary>
    RefProtected,

    /// <summary>Other writers won every try.</summary>
    PushRetriesExhausted,

    /// <summary>The ref names a branch that isn't Xping history: its tip has no <c>meta.json</c>.</summary>
    NotHistory,

    /// <summary>The history can't be read: a tree or read over its limit, or a blob missing.</summary>
    Unreadable,
}

/// <summary>
/// A history store call failed (Spec 026 §9). The message has git's stderr with every secret form
/// replaced by <c>***</c>, cut to 2 000 characters.
/// </summary>
public sealed class HistoryStoreException : Exception
{
    /// <summary>Initializes a new instance.</summary>
    public HistoryStoreException()
    {
    }

    /// <summary>Initializes a new instance.</summary>
    /// <param name="message">What went wrong; never a secret.</param>
    public HistoryStoreException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance with a cause.</summary>
    /// <param name="message">What went wrong; never a secret.</param>
    /// <param name="innerException">The cause.</param>
    public HistoryStoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance.</summary>
    /// <param name="failure">Why it failed.</param>
    /// <param name="message">What went wrong; never a secret.</param>
    public HistoryStoreException(HistoryStoreFailure failure, string message)
        : base(message)
    {
        Failure = failure;
    }

    /// <summary>Why it failed.</summary>
    public HistoryStoreFailure Failure { get; }

    /// <summary>The read failure as XPD042: the command goes on without history (Spec 038).</summary>
    /// <returns>The diagnostic.</returns>
    public Diagnostic ToDiagnostic() =>
        DiagnosticCodes.Create(DiagnosticCodes.HistoryUnavailable, "History is unavailable: " + Message);
}
