// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.Fingerprints.Fp;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>XP008 (Spec 033 §7).</summary>
public sealed class FingerprintMissingTests
{
    [Fact]
    public void AnAddedTestWithoutAFingerprintFires()
    {
        TestFacts added = T("AddsItem", line: 12);
        FileFacts file = File(null, [added], status: FileChangeStatus.Added);

        Finding finding = Assert.Single(Run(Xp008, [Added(file, added)]));

        Assert.Equal("No fingerprint, so a rename loses this test's history; run `xping fingerprint add`.", finding.Message);
        Assert.Null(finding.Ceiling);
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Evidence item = Assert.Single(finding.Evidence);
        Assert.Equal(("fingerprintMissing", "added", 12L, "Added without a fingerprint."), (item.Kind, item.Data["change"].TextValue, item.Data["line"].WholeNumberValue, item.Text));
        Assert.Equal(FindingLocation.From(Head(file, added)), Assert.Single(finding.Locations));
    }

    [Fact]
    public void AModifiedTestWithoutAFingerprintFires()
    {
        Evidence item = Assert.Single(Assert.Single(Run(Xp008, FingerprintChangedTests.Edited(null, null))).Evidence);

        Assert.Equal(("modified", "Changed without a fingerprint."), (item.Data["change"].TextValue, item.Text));
    }

    [Fact]
    public void ARemovalIsReportedOnlyByXP007()
    {
        // A renamed test.
        TestFacts old = T("AddsItem", F);
        TestFacts renamed = T("AddsOneItem");
        FileFacts file = File([old], [renamed]);
        TestChange[] rename = [Pair(TestChangeKind.Renamed, Base(file, old), Head(file, renamed), TestPairing.Body, 0.95)];
        Assert.Empty(Run(Xp008, rename));
        Assert.Single(Run(Xp007, rename));

        // A split's successor.
        TestFacts successor = T("AddsItem");
        TestFacts part = T("AddsItemWithCoupon", G, line: 30);
        FileFacts split = File([old], [successor, part]);
        TestVersion before = Base(split, old);
        Assert.Empty(Run(Xp008,
        [
            Pair(TestChangeKind.Split, before, Head(split, successor), TestPairing.Name),
            Pair(TestChangeKind.Split, before, Head(split, part), TestPairing.Containment, isPrimary: false),
        ]));

        // A merge with a predecessor.
        TestFacts source = T("AddsTwoItems", G, line: 30);
        TestFacts merged = T("AddsItem");
        FileFacts merge = File([old, source], [merged]);
        TestVersion after = Head(merge, merged);
        Assert.Empty(Run(Xp008,
        [
            Pair(TestChangeKind.Merged, Base(merge, old), after, TestPairing.Name),
            Pair(TestChangeKind.Merged, Base(merge, source), after, TestPairing.Containment),
        ]));
    }

    [Fact]
    public void ASplitPartWithoutAFingerprintFires()
    {
        TestFacts old = T("Checkout", F);
        TestFacts successor = T("Checkout", F) with { Parameterized = true };
        TestFacts part = T("CheckoutWithCoupon", line: 30);
        FileFacts file = File([old], [successor, part]);
        TestVersion before = Base(file, old);

        Finding finding = Assert.Single(Run(Xp008,
        [
            Pair(TestChangeKind.Split, before, Head(file, successor), TestPairing.Name),
            Pair(TestChangeKind.Split, before, Head(file, part), TestPairing.Containment, isPrimary: false),
        ]));

        Assert.Equal(["CheckoutWithCoupon"], Subjects([finding]));
        Assert.Equal("split", Item(finding, "fingerprintMissing").Data["change"].TextValue);
    }

    [Fact]
    public void AMergeWithoutAPredecessorFires()
    {
        TestFacts first = T("AddsItem", F, line: 10);
        TestFacts second = T("AddsTwoItems", G, line: 30);
        TestFacts merged = T("AddsItems", line: 10);
        FileFacts file = File([first, second], [merged]);
        TestVersion after = Head(file, merged);

        Finding finding = Assert.Single(Run(Xp008,
        [
            Pair(TestChangeKind.Merged, Base(file, first), after, TestPairing.Containment),
            Pair(TestChangeKind.Merged, Base(file, second), after, TestPairing.Containment),
        ]));

        Assert.Equal(["AddsItems"], Subjects([finding]));
    }

    [Fact]
    public void ATestWithAFingerprintIsSilent() =>
        Assert.Empty(Run(Xp008, FingerprintChangedTests.Edited(F, F)));
}
