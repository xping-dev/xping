// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.Fingerprints;

/// <summary>
/// XP007 (Spec 033 §6): a test kept its identity (paired by name or body) but its fingerprint
/// changed or was removed. At most <c>info</c> when the old value stays on an established test: the
/// change most likely fixes a duplicate.
/// </summary>
public sealed class FingerprintChangedRule : IRule
{
    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.FingerprintChanged)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.TestChanges is not { } changes
            || context.FingerprintSearch is not { } search
            || context.ChangedFiles is not { } changedFiles)
        {
            return [];
        }

        FingerprintUses scope = FingerprintUses.Of(changes, changedFiles);
        List<Finding> findings = [];
        foreach (TestVersion version in scope.Judged)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // §6.1: at most one pair by name or body leads to a version; the first by old version if not.
            TestChange? change = scope.Into(version).FirstOrDefault(Fires);
            if (change is not null)
                findings.Add(Report(scope, change, search, changes, cancellationToken));
        }

        return findings;
    }

    private static bool Fires(TestChange change) =>
        change.Kind != TestChangeKind.Unchanged
        && FingerprintUses.IsIdentityPair(change)
        && change.PairedBy is TestPairing.Name or TestPairing.Body
        && change.Old!.Test.Fingerprint is { } old
        && !string.Equals(old, change.New!.Test.Fingerprint, StringComparison.Ordinal);

    private Finding Report(
        FingerprintUses scope,
        TestChange change,
        IFingerprintSearch search,
        IReadOnlyList<TestChange> changes,
        CancellationToken cancellationToken)
    {
        TestVersion old = change.Old!;
        TestVersion @new = change.New!;
        string fingerprint = old.Test.Fingerprint!;
        string? newFingerprint = @new.Test.Fingerprint;

        IReadOnlyList<OtherUse> others;
        try
        {
            others = scope.Others(fingerprint, @new, search, cancellationToken);
        }
        catch (FingerprintTooCommonException)
        {
            // §4.4: the old value has no established use, so the change gates.
            others = [];
        }

        // §8.2: established uses first, then the rest, each in path order.
        OtherUse[] cited = [.. others.Where(u => u.Established).Concat(others.Where(u => !u.Established))];
        bool duplicateFix = cited.Length > 0 && cited[0].Established;

        Dictionary<string, EvidenceValue> changed = new()
        {
            ["change"] = EvidenceValue.Of(newFingerprint is null ? "removed" : "changed"),
            ["oldFingerprint"] = EvidenceValue.Of(fingerprint),
        };
        if (newFingerprint is not null)
            changed["newFingerprint"] = EvidenceValue.Of(newFingerprint);
        changed["others"] = EvidenceValue.Of(others.Count);
        changed["duplicateFix"] = EvidenceValue.Of(duplicateFix);
        changed["oldLine"] = EvidenceValue.Of(old.Test.Span.Line);
        changed["newLine"] = EvidenceValue.Of(@new.Test.Span.Line);

        Dictionary<string, EvidenceValue> paired = new()
        {
            ["pairedBy"] = EvidenceValue.Of(change.PairedBy == TestPairing.Body ? "body" : "name"),
        };
        if (change.PairedBy == TestPairing.Body)
            paired["score"] = EvidenceValue.Of(change.Score!.Value);
        if (!string.Equals(old.Test.Name, @new.Test.Name, StringComparison.Ordinal))
            paired["previousName"] = EvidenceValue.Of(old.Test.Name);

        List<Evidence> evidence =
        [
            FingerprintText.Item("fingerprintChanged", changed, FingerprintText.Changed(fingerprint, newFingerprint)),
            FingerprintText.Item("testPaired", paired, FingerprintText.Paired(change)),
        ];
        List<FindingLocation> locations = [FindingLocation.From(@new), FindingLocation.From(old)];
        foreach (OtherUse use in cited.Take(FingerprintText.MaxCited))
        {
            (Evidence item, FindingLocation location) = FingerprintText.Use(fingerprint, use);
            evidence.Add(item);
            locations.Add(location);
        }

        string message = FingerprintText.ChangedMessage(fingerprint, newFingerprint, duplicateFix ? cited[0] : null, others.Count);
        return new Finding(
            FindingIds.ForTest(Descriptor.Id, @new, changes, null),
            Descriptor.Id,
            TestSubject.From(change),
            locations.Distinct(),
            FindingText.Sentence(message),
            evidence,
            DetectionConfidence.High,
            duplicateFix ? PolicyLevel.Info : null);
    }
}
