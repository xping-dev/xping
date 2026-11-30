// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Rules.Inputs;

/// <summary>
/// Finds fingerprint uses on head (Spec 004 §7.6, owner Spec 033). Read-only and deterministic for
/// a given checkout, so a rule stays a pure function of its context.
/// </summary>
public interface IFingerprintSearch
{
    /// <summary>Tests on head whose fingerprint marker holds <paramref name="fingerprint"/>.</summary>
    /// <param name="fingerprint">The normalized fingerprint.</param>
    /// <returns>The uses, in path then line order.</returns>
    IReadOnlyList<FingerprintUse> Find(string fingerprint);
}

/// <summary>One test on head that carries a fingerprint (Spec 004 §7.6).</summary>
/// <param name="Path">The repo-relative path.</param>
/// <param name="TestName">The test's declaring name.</param>
/// <param name="Span">The declaration.</param>
public sealed record FingerprintUse(string Path, string TestName, Span Span);
