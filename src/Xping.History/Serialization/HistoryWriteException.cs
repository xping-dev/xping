// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Serialization;

/// <summary>
/// A writer refused a file readers would reject (Spec 006 §9.3): over the size limit, against the
/// schema or breaking an invariant. Nothing was written. The caller adds the path to its message.
/// </summary>
public sealed class HistoryWriteException : Exception
{
    /// <summary>Initializes a new instance.</summary>
    public HistoryWriteException()
    {
    }

    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">Why the file was refused.</param>
    public HistoryWriteException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance with a message and a cause.</summary>
    /// <param name="message">Why the file was refused.</param>
    /// <param name="innerException">The cause.</param>
    public HistoryWriteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
