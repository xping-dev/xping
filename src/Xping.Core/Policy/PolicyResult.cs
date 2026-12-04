// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Rules;

namespace Xping.Core.Policy;

/// <summary>A level and the config entry that set it (Spec 019 §4.1).</summary>
/// <param name="Level">The level.</param>
/// <param name="EntryPath">
/// The key that set it, dotted, with list indexes: <c>policy.rules.XP001</c>,
/// <c>overrides[2].policy.default</c>, <c>policy.agents.categories.weakening</c>. Null for the catalog
/// default and a locked rule. The overlay's entry only when it raised the level.
/// </param>
public sealed record PolicyDecision(PolicyLevel Level, string? EntryPath);

/// <summary>What <see cref="PolicyEngine.Resolve"/> returns (Spec 019 §3).</summary>
/// <param name="Findings">The findings after policy, never <c>off</c>, in <see cref="Findings.FindingOrder"/>.</param>
/// <param name="Summary">Which policy was applied and why.</param>
/// <param name="Diagnostics">Policy diagnostics (XPD032, Spec 019 §6.5).</param>
public sealed record PolicyResult(
    IReadOnlyList<ResolvedFinding> Findings,
    PolicySummary Summary,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Who wrote the change and why Xping thinks so (Spec 050 §5, §8).</summary>
/// <param name="Authorship">The verdict.</param>
/// <param name="Signals">The reasons, in Spec 050's order.</param>
public sealed record AuthorshipVerdict(Authorship Authorship, IReadOnlyList<PolicySignal> Signals)
{
    /// <summary>
    /// Unknown, without signals: no change set, a push or a merge queue (Spec 050 §3.3), or before
    /// Spec 050 ships. The base policy applies.
    /// </summary>
    public static AuthorshipVerdict Unknown { get; } = new(Authorship.Unknown, []);

    /// <inheritdoc />
    public bool Equals(AuthorshipVerdict? other) =>
        other is not null && Authorship == other.Authorship && ListEquality.Equal(Signals, other.Signals);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Authorship, ListEquality.Hash(Signals));
}
