// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Serialization;
using Xping.Session.Identity;

namespace Xping.Session.Models.Executions;

/// <summary>
/// Which test an execution ran (Spec 001 §3.5). Spec 002 §2 defines what each field holds and §3
/// how <see cref="Key"/> is built.
/// </summary>
public sealed record TestIdentity
{
    /// <summary>
    /// The join key for history (Spec 002 §3): <c>fp:</c>fingerprint[<c>@</c>concreteClass][<c>#</c>caseId]
    /// or <c>fqn:</c>runName[<c>#</c>caseId]. Stored, never recomputed when read.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>What <see cref="Key"/> was built from.</summary>
    public required IdentityKeyKind KeyKind { get; init; }

    /// <summary>The fingerprint, trimmed: an opaque string, compared ordinal.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>
    /// The canonical <c>Namespace.Class.Method</c> where the method is declared (the base class for
    /// an inherited test), or the class it ran on when the producer can't tell.
    /// </summary>
    public required string FullyQualifiedName { get; init; }

    /// <summary>The class the test ran on, when it differs from the declaring class (inherited tests).</summary>
    public string? ConcreteClass { get; init; }

    /// <summary>The canonical case ID of one case of a parameterized test.</summary>
    public string? CaseId { get; init; }

    /// <summary>Where <see cref="CaseId"/> came from.</summary>
    public CaseIdSource? CaseIdSource { get; init; }

    /// <summary>The display name, raw, as the producer gave it.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The test assembly or project name.</summary>
    public string? Assembly { get; init; }

    /// <summary>Where the test is declared.</summary>
    public SourceLocation? Source { get; init; }

    /// <summary>
    /// <see langword="true"/> when two different tests in the session share <see cref="Key"/> and
    /// the run-level pass couldn't split them (Spec 002 §7); absent otherwise. History keeps no
    /// record of such executions.
    /// </summary>
    public bool? Indistinct { get; init; }

    /// <summary>
    /// Why the case ID can't be trusted (Spec 002 §5.4). Set by <c>TestIdentityBuilder</c> and read
    /// and cleared by <c>TestSessionBuilder.Build()</c>, so a built session never carries it.
    /// </summary>
    [JsonIgnore]
    internal CaseIdUnsafeReason? CaseIdUnsafe { get; init; }
}

/// <summary>What an identity key was built from.</summary>
public enum IdentityKeyKind
{
    /// <summary>A <c>[TestFingerprint]</c> value.</summary>
    Fingerprint,

    /// <summary>The fully qualified name.</summary>
    Fqn,
}

/// <summary>Where a case ID came from.</summary>
public enum CaseIdSource
{
    /// <summary>Exact, from the SDK.</summary>
    Producer,

    /// <summary>Derived from the display name.</summary>
    DisplayName,
}

/// <summary>A place in the repository's source.</summary>
public sealed record SourceLocation
{
    /// <summary>The file, repo-relative with <c>/</c> separators.</summary>
    public required string File { get; init; }

    /// <summary>The line, from 1.</summary>
    public int? Line { get; init; }
}
