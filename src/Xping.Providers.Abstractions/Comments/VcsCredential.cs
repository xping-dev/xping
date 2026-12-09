// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Core/Xping.Application/Core/Services/VcsIntegration/VcsCredential.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

namespace Xping.Providers.Comments;

/// <summary>A token from the CI job's environment, for the provider API or git (Spec 008 §7).</summary>
/// <remarks>
/// Just the token: no kind and no expiry. The CLI only ever holds the job's own tokens, and only
/// for the length of one run, so there is nothing to refresh or tell apart.
/// </remarks>
/// <param name="Token">The token. Never logged.</param>
public sealed record VcsCredential(string Token)
{
    // The token never reaches a log line through a record ToString.
    /// <inheritdoc />
    public override string ToString() => "VcsCredential { Token = [redacted] }";
}
