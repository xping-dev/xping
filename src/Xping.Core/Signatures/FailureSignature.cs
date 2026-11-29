// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Signatures;

/// <summary>
/// What one failure looked like, reduced to something two failures can be compared by.
/// </summary>
/// <remarks>
/// <para>
/// The readable components travel with the hash rather than being recoverable from it. The hash
/// exists only for grouping; a renderer showing a developer why two failures were grouped, and a
/// model asked to reason about them, both need the text.
/// </para>
/// <para>
/// TODO(spec 001 phase 2): replaced by the stored <c>failure.signature</c>. Until then computed from
/// the raw <c>failure.message</c> and <c>failure.stackTrace</c>.
/// </para>
/// </remarks>
/// <param name="Hash">Stable identity used to group failures. Never <see cref="object.GetHashCode"/>.</param>
/// <param name="ExceptionType">The type the adapter recorded, or <see langword="null"/> when it recorded none.</param>
/// <param name="NormalisedMessage">The error message with run-varying detail replaced by tokens.</param>
/// <param name="Frames">The frames that contributed, method signature only.</param>
/// <param name="Degraded">
/// Whether the frames are worse than intended — no user frames were found and framework frames were
/// used instead, or there were no frames at all.
/// </param>
/// <param name="Unavailable">
/// Whether the adapter recorded nothing to build a signature from. Such a signature is keyed on the
/// test itself and can never group with another test's failure.
/// </param>
/// <param name="TimedOut">
/// Whether the failures carrying it timed out. Part of the hash, so a signature never mixes timed-out
/// and failed attempts.
/// </param>
internal sealed record FailureSignature(
    string Hash,
    string? ExceptionType,
    string NormalisedMessage,
    IReadOnlyList<string> Frames,
    bool Degraded,
    bool Unavailable,
    bool TimedOut);
