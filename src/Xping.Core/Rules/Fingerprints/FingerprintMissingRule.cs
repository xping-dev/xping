// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.Fingerprints;

/// <summary>
/// XP008 (Spec 033 §7): a test the diff added or changed has no fingerprint. A fingerprint the
/// diff removed is XP007's, reported once.
/// </summary>
public sealed class FingerprintMissingRule : IRule
{
    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.FingerprintMissing)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.TestChanges is not { } changes)
            return [];

        FingerprintUses scope = FingerprintUses.Of(changes, null);
        List<Finding> findings = [];
        foreach (TestVersion version in scope.Judged)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (version.Test.Fingerprint is not null || Removed(scope, version))
                continue;

            TestChange change = scope.ChangeOf(version);
            Evidence item = FingerprintText.Item(
                "fingerprintMissing",
                new()
                {
                    ["change"] = EvidenceValue.Of(FingerprintText.Kind(change.Kind)),
                    ["line"] = EvidenceValue.Of(version.Test.Span.Line),
                },
                FingerprintText.Missing(change.Kind));
            findings.Add(new Finding(
                FindingIds.ForTest(Descriptor.Id, version, changes, null),
                Descriptor.Id,
                TestSubject.From(change),
                [FindingLocation.From(version)],
                FingerprintText.MissingMessage,
                [item],
                DetectionConfidence.High));
        }

        return findings;
    }

    // §7: an identity pair by name or body from a fingerprinted test is XP007's "removed".
    private static bool Removed(FingerprintUses scope, TestVersion version) =>
        scope.Into(version).Any(c =>
            FingerprintUses.IsIdentityPair(c)
            && c.PairedBy is TestPairing.Name or TestPairing.Body
            && c.Old!.Test.Fingerprint is not null);
}
