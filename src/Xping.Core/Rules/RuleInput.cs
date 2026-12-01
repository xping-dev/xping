// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>An input a rule can read (Spec 004 §6.2).</summary>
public enum RuleInput
{
    /// <summary>The paired test versions of the change set.</summary>
    TestChanges,

    /// <summary>The changed files with their roles.</summary>
    ChangedFiles,

    /// <summary>The test results of this run.</summary>
    Results,

    /// <summary>Execution history from the default branch.</summary>
    Baselines,

    /// <summary>The pull request title, description and commit messages.</summary>
    PullRequestText,

    /// <summary>Fingerprint uses on head.</summary>
    FingerprintSearch,
}

/// <summary>
/// One input a rule declares (Spec 004 §6.2). A missing required input skips the rule; a missing
/// optional one reaches it as null.
/// </summary>
/// <param name="Input">The input.</param>
/// <param name="Required">Whether the rule can't run without it.</param>
public sealed record RuleInputRequirement(RuleInput Input, bool Required);
