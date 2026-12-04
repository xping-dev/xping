// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Models.Executions;

/// <summary>Why an execution failed (Spec 001 §3.7).</summary>
public sealed record Failure
{
    /// <summary>The exception's full type name, as reported.</summary>
    public string? ExceptionType { get; init; }

    /// <summary>The message, raw. Sensitive: dropped from anything that leaves the machine.</summary>
    public string? Message { get; init; }

    /// <summary>The stack trace, raw. Sensitive: dropped from anything that leaves the machine.</summary>
    public string? StackTrace { get; init; }

    /// <summary>Where in the test lifecycle the failure happened. Absent: unknown.</summary>
    public FailureSite? Site { get; init; }

    /// <summary>The failure signature. Absent when there is nothing to sign.</summary>
    public FailureSignature? Signature { get; init; }
}

/// <summary>
/// A stored failure signature (Spec 001 §3.8, algorithm in §4). Compared only when
/// <see cref="Version"/> and <see cref="Dialect"/> are both equal.
/// </summary>
public sealed record FailureSignature
{
    /// <summary>The signature algorithm version.</summary>
    public required int Version { get; init; }

    /// <summary>16 lowercase hex characters.</summary>
    public required string Hash { get; init; }

    /// <summary>The stack trace language the frames were read as.</summary>
    public required SignatureDialect Dialect { get; init; }

    /// <summary>Whether user frames were found.</summary>
    public required SignatureQuality Quality { get; init; }

    /// <summary>A trimmed copy of <see cref="Failure.ExceptionType"/>, so history can still name it.</summary>
    public string? ExceptionType { get; init; }

    /// <summary>A copy of <see cref="Failure.Site"/>. Not part of the hash.</summary>
    public FailureSite? Site { get; init; }
}

/// <summary>The stack trace language a signature's frames were read as.</summary>
public enum SignatureDialect
{
    /// <summary>.NET.</summary>
    [System.Text.Json.Serialization.JsonStringEnumMemberName("dotnet")]
    DotNet,

    /// <summary>Java, Kotlin, Scala.</summary>
    Jvm,

    /// <summary>Python.</summary>
    Python,

    /// <summary>Node/V8.</summary>
    [System.Text.Json.Serialization.JsonStringEnumMemberName("javascript")]
    JavaScript,

    /// <summary>Go: <c>go test</c> output as gotestsum and go-junit-report write it.</summary>
    Go,

    /// <summary>No frames read.</summary>
    None,
}

/// <summary>How much of a trace a signature rests on.</summary>
public enum SignatureQuality
{
    /// <summary>User frames were found.</summary>
    Full,

    /// <summary>Framework frames only, or no frames. Also how an unknown value is read.</summary>
    Degraded,
}
