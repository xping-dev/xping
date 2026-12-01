// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>
/// Every rule's descriptor (Spec 004 §3.3): the single source for docs, SARIF and config
/// validation.
/// </summary>
public static class RuleCatalog
{
    private static readonly RuleInputRequirement TestChanges = new(RuleInput.TestChanges, Required: true);
    private static readonly RuleInputRequirement ChangedFiles = new(RuleInput.ChangedFiles, Required: true);
    private static readonly RuleInputRequirement FingerprintSearch = new(RuleInput.FingerprintSearch, Required: true);
    private static readonly RuleInputRequirement OptionalBaselines = new(RuleInput.Baselines, Required: false);

    /// <summary>One descriptor per rule ID, in ID order.</summary>
    public static IReadOnlyList<RuleDescriptor> All { get; } =
    [
        new(RuleIds.AssertionRemoved, "assertion-removed", RuleCategory.Weakening,
            "Assertion removed or weakened", PolicyLevel.Warn, LevelLocked: false, [TestChanges]),
        new(RuleIds.TimeoutLoosened, "timeout-loosened", RuleCategory.Weakening,
            "Timeout loosened", PolicyLevel.Warn, LevelLocked: false,
            [TestChanges, OptionalBaselines, new(RuleInput.Results, Required: false)]),
        new(RuleIds.TestSkipped, "test-skipped", RuleCategory.Weakening,
            "Test skipped, disabled or deleted", PolicyLevel.Warn, LevelLocked: false,
            [TestChanges, OptionalBaselines, new(RuleInput.PullRequestText, Required: false)]),
        new(RuleIds.SutMocked, "sut-mocked", RuleCategory.Weakening,
            "Class under test mocked", PolicyLevel.Warn, LevelLocked: false, [TestChanges]),
        new(RuleIds.FailureTriage, "failure-triage", RuleCategory.Triage,
            "Failing test triage", PolicyLevel.Info, LevelLocked: true,
            [
                new(RuleInput.Results, Required: true), OptionalBaselines,
                new(RuleInput.TestChanges, Required: false), new(RuleInput.ChangedFiles, Required: false),
            ]),
        new(RuleIds.FingerprintDuplicated, "fingerprint-duplicated", RuleCategory.Fingerprint,
            "Fingerprint duplicated", PolicyLevel.Warn, LevelLocked: false, [TestChanges, FingerprintSearch]),
        new(RuleIds.FingerprintChanged, "fingerprint-changed", RuleCategory.Fingerprint,
            "Fingerprint changed", PolicyLevel.Warn, LevelLocked: false, [TestChanges, FingerprintSearch]),
        new(RuleIds.FingerprintMissing, "fingerprint-missing", RuleCategory.Fingerprint,
            "Test without a fingerprint", PolicyLevel.Info, LevelLocked: false, [TestChanges]),
        new(RuleIds.ExpectationChanged, "expectation-changed", RuleCategory.Review,
            "Expected value changed", PolicyLevel.Info, LevelLocked: false, [TestChanges, ChangedFiles]),
        new(RuleIds.PipelineWeakened, "pipeline-weakened", RuleCategory.Pipeline,
            "Test pipeline weakened", PolicyLevel.Warn, LevelLocked: false, [ChangedFiles]),
    ];

    /// <summary>The descriptor of <paramref name="ruleId"/>, compared ordinal.</summary>
    /// <param name="ruleId">A rule ID such as <c>XP001</c>.</param>
    /// <returns>The descriptor, or null when no rule has that ID.</returns>
    public static RuleDescriptor? Find(string ruleId) =>
        All.FirstOrDefault(rule => string.Equals(rule.Id, ruleId, StringComparison.Ordinal));
}
