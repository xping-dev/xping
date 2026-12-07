// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>
/// Every rule's descriptor (Spec 004 §3.3): the single source for docs, SARIF and config
/// validation.
/// </summary>
public static class RuleCatalog
{
    /// <summary>
    /// Where rule pages live on the docs site (Spec 046 §3.3). Xping prints these URLs; it never
    /// fetches them.
    /// </summary>
    public const string DocsBaseUrl = "https://docs.xping.io/reference/rules/";

    private static readonly RuleInputRequirement TestChanges = new(RuleInput.TestChanges, Required: true);
    private static readonly RuleInputRequirement ChangedFiles = new(RuleInput.ChangedFiles, Required: true);
    private static readonly RuleInputRequirement FingerprintSearch = new(RuleInput.FingerprintSearch, Required: true);
    private static readonly RuleInputRequirement OptionalBaselines = new(RuleInput.Baselines, Required: false);

    /// <summary>One descriptor per rule ID, in ID order.</summary>
    public static IReadOnlyList<RuleDescriptor> All { get; } =
    [
        new(RuleIds.AssertionRemoved, "assertion-removed", RuleCategory.Weakening,
            "Assertion removed or weakened", PolicyLevel.Warn, LevelLocked: false, [TestChanges],
            "A test checks less than before: an assertion was removed, made weaker or looser, or moved where its failure is caught.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.TimeoutLoosened, "timeout-loosened", RuleCategory.Weakening,
            "Timeout loosened", PolicyLevel.Warn, LevelLocked: false,
            [TestChanges, OptionalBaselines, new(RuleInput.Results, Required: false), new(RuleInput.ChangedFiles, Required: false)],
            "A test gave itself more time: a timeout was raised at least twofold, made unlimited or removed.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.TestSkipped, "test-skipped", RuleCategory.Weakening,
            "Test skipped, disabled or deleted", PolicyLevel.Warn, LevelLocked: false,
            [TestChanges, OptionalBaselines, new(RuleInput.PullRequestText, Required: false), new(RuleInput.ChangedFiles, Required: false)],
            "A test stopped running: it was skipped, disabled or deleted. A claim that it is flaky is checked against history.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.SutMocked, "sut-mocked", RuleCategory.Weakening,
            "Class under test mocked", PolicyLevel.Warn, LevelLocked: false, [TestChanges],
            "A test no longer tests the real class: the class under test is mocked, or the test asserts a value its own mock returns.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.FailureTriage, "failure-triage", RuleCategory.Triage,
            "Failing test triage", PolicyLevel.Info, LevelLocked: true,
            [
                new(RuleInput.Results, Required: true), OptionalBaselines,
                new(RuleInput.TestChanges, Required: false), new(RuleInput.ChangedFiles, Required: false),
            ],
            "Each failing test gets a verdict: flaky, likely real, order dependent, already broken on the default branch, or not enough evidence to say.",
            InlineSuppressible: false, SuppressionTargetKind.Test),
        new(RuleIds.FingerprintDuplicated, "fingerprint-duplicated", RuleCategory.Fingerprint,
            "Fingerprint duplicated", PolicyLevel.Warn, LevelLocked: false, [TestChanges, FingerprintSearch],
            "A test in the change carries a fingerprint that another test also carries, so their histories would mix.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.FingerprintChanged, "fingerprint-changed", RuleCategory.Fingerprint,
            "Fingerprint changed", PolicyLevel.Warn, LevelLocked: false, [TestChanges, FingerprintSearch, ChangedFiles],
            "A test kept its identity, but its fingerprint changed or was removed, so its history would be lost.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.FingerprintMissing, "fingerprint-missing", RuleCategory.Fingerprint,
            "Test without a fingerprint", PolicyLevel.Info, LevelLocked: false, [TestChanges],
            "A test added or changed in the change has no fingerprint, so renaming it would start a new history.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.ExpectationChanged, "expectation-changed", RuleCategory.Review,
            "Expected value changed", PolicyLevel.Info, LevelLocked: false, [TestChanges, ChangedFiles],
            "An expected value or snapshot changed while the assertion kept its strength. A person should confirm the new value.",
            InlineSuppressible: true, SuppressionTargetKind.Test),
        new(RuleIds.PipelineWeakened, "pipeline-weakened", RuleCategory.Pipeline,
            "Test pipeline weakened", PolicyLevel.Warn, LevelLocked: false, [ChangedFiles],
            "A change to a pipeline, test config or build file makes failing tests stop failing the build.",
            InlineSuppressible: false, SuppressionTargetKind.Path),
    ];

    /// <summary>The descriptor of <paramref name="ruleId"/>, compared ordinal.</summary>
    /// <param name="ruleId">A rule ID such as <c>XP001</c>.</param>
    /// <returns>The descriptor, or null when no rule has that ID.</returns>
    public static RuleDescriptor? Find(string ruleId) =>
        All.FirstOrDefault(rule => string.Equals(rule.Id, ruleId, StringComparison.Ordinal));

    /// <summary>
    /// The rule's page on the docs site, keyed by ID so a slug or title change never breaks a link
    /// (Spec 046 §3.3).
    /// </summary>
    /// <param name="rule">A catalog descriptor.</param>
    /// <returns><see cref="DocsBaseUrl"/> plus the lowercase ID and <c>.html</c>.</returns>
    public static Uri HelpUri(RuleDescriptor rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
#pragma warning disable CA1308 // The page name is the lowercase ID (docs/reference/rules/xp001.md); this is a URL path, not a comparison.
        return new Uri(DocsBaseUrl + rule.Id.ToLowerInvariant() + ".html", UriKind.Absolute);
#pragma warning restore CA1308
    }
}
