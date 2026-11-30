// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Identity;

/// <summary>
/// A method the run-level case resolution demoted to its method key or marked indistinct (Spec 002
/// §7). Importers turn each into a diagnostic.
/// </summary>
/// <param name="MethodKey">The method key every execution of the method now has.</param>
/// <param name="RunName">The method's run name (Spec 002 §2).</param>
/// <param name="Reason">Why.</param>
/// <param name="ExampleDisplayName">The display name of an execution that shows it, when it had one.</param>
public sealed record IdentityNote(string MethodKey, string RunName, IdentityNoteReason Reason, string? ExampleDisplayName);

/// <summary>Why a method was demoted or marked indistinct (Spec 002 §7).</summary>
public enum IdentityNoteReason
{
    /// <summary>A case's display name was cut short.</summary>
    Truncated,

    /// <summary>A case's argument printed only its type's name.</summary>
    TypeNameOnly,

    /// <summary>A case's argument list didn't balance.</summary>
    Unparsable,

    /// <summary>Two cases printed alike: same key, target, assembly and attempt.</summary>
    Collision,

    /// <summary>
    /// Two executions share a key with no case part, so demotion can't split them. They are marked
    /// <see cref="Models.Executions.TestIdentity.Indistinct"/> and history keeps no record of them.
    /// </summary>
    Indistinct,
}
