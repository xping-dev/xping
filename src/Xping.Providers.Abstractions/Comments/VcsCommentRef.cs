// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Core/Xping.Application/Core/Services/VcsIntegration/VcsCommentRef.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

namespace Xping.Providers.Comments;

/// <summary>Provider-specific JSON naming a comment. Only the client that wrote it parses it.</summary>
/// <param name="Json">The JSON.</param>
public sealed record VcsCommentRef(string Json);
