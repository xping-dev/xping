// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.Fingerprints;

/// <summary>
/// XP006 (Spec 033 §5): a test the diff added or changed carries a fingerprint another live test
/// on head also carries. At most <c>info</c> when the test had the value before the diff.
/// </summary>
public sealed class FingerprintDuplicatedRule : IRule
{
    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.FingerprintDuplicated)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.TestChanges is not { } changes || context.FingerprintSearch is not { } search)
            return [];

        FingerprintUses scope = FingerprintUses.Of(changes, null);
        List<Finding> findings = [];
        foreach (TestVersion version in scope.Judged)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (version.Test.Fingerprint is not { } fingerprint)
                continue;

            IReadOnlyList<OtherUse> others;
            try
            {
                others = scope.Others(fingerprint, version, search, cancellationToken);
            }
            catch (FingerprintTooCommonException)
            {
                // §4.4: a slug value can't be looked up, so this test can't be judged.
                continue;
            }

            if (others.Count > 0)
                findings.Add(Report(scope, version, fingerprint, others, changes));
        }

        return findings;
    }

    private Finding Report(FingerprintUses scope, TestVersion version, string fingerprint, IReadOnlyList<OtherUse> others, IReadOnlyList<TestChange> changes)
    {
        bool kept = scope.IsKept(version);
        TestChange change = scope.ChangeOf(version);

        List<Evidence> evidence =
        [
            FingerprintText.Item(
                "fingerprintDuplicated",
                new()
                {
                    ["fingerprint"] = EvidenceValue.Of(fingerprint),
                    ["others"] = EvidenceValue.Of(others.Count),
                    ["kept"] = EvidenceValue.Of(kept),
                },
                FingerprintText.Duplicated(fingerprint, others.Count, kept)),
        ];
        List<FindingLocation> locations = [FindingLocation.From(version)];
        foreach (OtherUse use in others.Take(FingerprintText.MaxCited))
        {
            (Evidence item, FindingLocation location) = FingerprintText.Use(fingerprint, use);
            evidence.Add(item);
            locations.Add(location);
        }

        return new Finding(
            FindingIds.ForTest(Descriptor.Id, version, changes, null),
            Descriptor.Id,
            TestSubject.From(change),
            locations,
            FindingText.Sentence(FingerprintText.DuplicatedMessage(fingerprint, others[0], others.Count, kept)),
            evidence,
            DetectionConfidence.High,
            kept ? PolicyLevel.Info : null);
    }
}
