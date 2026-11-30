// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules.Inputs;

/// <summary>
/// The pull request's text (Spec 004 §7.5, owner Spec 008). Untrusted: rules match keywords in it
/// and quote it, never interpret it.
/// </summary>
/// <param name="Title">The title; null with <c>--local</c>.</param>
/// <param name="Description">The description; null with <c>--local</c> or when empty.</param>
/// <param name="CommitMessages">The commit messages.</param>
public sealed record PullRequestText(string? Title, string? Description, IReadOnlyList<string> CommitMessages);
