// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>
/// Stable rule identifiers (Spec 004 §3.3). IDs are never reused or renumbered: suppressions and
/// policies refer to them.
/// </summary>
/// <remarks>
/// TODO(spec): the rule classes (Specs 028–033, 085, 086), the engine (Spec 018) and policy
/// evaluation (Spec 019).
/// </remarks>
public static class RuleIds
{
    /// <summary>An assertion was removed or weakened.</summary>
    public const string AssertionRemoved = "XP001";

    /// <summary>A test timeout was loosened.</summary>
    public const string TimeoutLoosened = "XP002";

    /// <summary>A test was skipped, disabled or deleted.</summary>
    public const string TestSkipped = "XP003";

    /// <summary>The class under test was replaced by a mock.</summary>
    public const string SutMocked = "XP004";

    /// <summary>Failure triage: flaky versus real regression.</summary>
    public const string FailureTriage = "XP005";

    /// <summary>Two tests share one fingerprint.</summary>
    public const string FingerprintDuplicated = "XP006";

    /// <summary>A test's fingerprint changed.</summary>
    public const string FingerprintChanged = "XP007";

    /// <summary>A test has no fingerprint.</summary>
    public const string FingerprintMissing = "XP008";

    /// <summary>An expected value or snapshot changed.</summary>
    public const string ExpectationChanged = "XP009";

    /// <summary>The test pipeline was weakened.</summary>
    public const string PipelineWeakened = "XP010";

    /// <summary>All rule IDs defined so far, in ID order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        AssertionRemoved, TimeoutLoosened, TestSkipped, SutMocked, FailureTriage,
        FingerprintDuplicated, FingerprintChanged, FingerprintMissing, ExpectationChanged, PipelineWeakened,
    ];
}
