// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Core/Xping.Application/Core/Services/VcsIntegration/VcsCredential.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

namespace Xping.Providers.Comments;

/// <summary>A token from the CI job's environment, for the provider API or git (Spec 008 §7).</summary>
/// <remarks>
/// The dashboard's version also carried a kind (GitHub App or access token) and an expiry for tokens it
/// stored. The CLI only ever holds the job's own tokens for the length of one run.
/// </remarks>
/// <param name="Token">The token. Never logged.</param>
public sealed record VcsCredential(string Token)
{
    // The token never reaches a log line through a record ToString.
    /// <inheritdoc />
    public override string ToString() => "VcsCredential { Token = [redacted] }";
}
