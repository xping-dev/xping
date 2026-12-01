// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using Xping.Core.Diagnostics;

namespace Xping.History.Serialization;

/// <summary>The outcome of reading one history file (Spec 006 §4, §9.3). Reading never throws for bad content.</summary>
/// <typeparam name="T">The file's model.</typeparam>
public sealed record HistoryRead<T>
    where T : class
{
    internal HistoryRead(HistoryReadStatus status, T? value, Diagnostic? diagnostic)
    {
        Status = status;
        Value = value;
        Diagnostic = diagnostic;
    }

    /// <summary>Whether the file was read, is invalid, or is of a newer major.</summary>
    public HistoryReadStatus Status { get; }

    /// <summary>The file, when <see cref="Status"/> is <see cref="HistoryReadStatus.Valid"/>.</summary>
    public T? Value { get; }

    /// <summary>
    /// <c>XPD013 HistoryFileInvalid</c> or <c>XPD014 HistoryVersionUnsupported</c> naming the path;
    /// null for a valid file. The reader of the whole history decides which to report (§9.3).
    /// </summary>
    public Diagnostic? Diagnostic { get; }

    /// <summary>Why the file is invalid, without the path; for writers' messages.</summary>
    internal string? Reason { get; init; }

    /// <summary>Whether the file was read.</summary>
    [MemberNotNullWhen(true, nameof(Value))]
    public bool IsValid => Status == HistoryReadStatus.Valid;
}

/// <summary>What reading a history file found.</summary>
public enum HistoryReadStatus
{
    /// <summary>The file was read.</summary>
    Valid,

    /// <summary>
    /// The file is over the size limit, isn't JSON, fails the schema or breaks an invariant (§9.3).
    /// A run file is skipped, a shard dropped; an invalid <c>state.json</c> or <c>meta.json</c> means
    /// no history.
    /// </summary>
    Invalid,

    /// <summary>The file is of a newer major: the whole history is unavailable (§4).</summary>
    NewerMajor,
}
