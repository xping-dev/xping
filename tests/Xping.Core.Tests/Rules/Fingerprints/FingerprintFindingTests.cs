// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Fingerprints;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.Fingerprints.Fp;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>The findings' shape and text (Spec 033 §8).</summary>
public sealed class FingerprintFindingTests
{
    [Fact]
    public void MessagesMatchTheExamples()
    {
        // XP006, introduced and kept, with more than one other use.
        TestFacts original = T("AddsItem", F, line: 10);
        TestFacts edited = original with { Parameterized = true };
        TestFacts copy = T("AddsTwoItems", F, line: 30);
        TestFacts third = T("AddsThreeItems", F, line: 50);
        FileFacts file = File([original, third], [edited, copy, third]);
        IReadOnlyList<Finding> xp006 = Run(Xp006, [Modified(file, original, edited), Added(file, copy), Unchanged(file, third)]);
        Assert.Equal($"Fingerprint `{F}` is also on `CartTests.AddsItem` (and 1 more).", On(xp006, "AddsTwoItems").Message);
        Assert.Equal($"Fingerprint `{F}` is also on `CartTests.AddsTwoItems` (and 1 more); this test already had it.", On(xp006, "AddsItem").Message);

        // XP007, all four rows.
        Assert.Equal(
            $"Fingerprint changed from `{F}` to `{G}`: the test's history stays under the old one.",
            Assert.Single(Run(Xp007, FingerprintChangedTests.Edited(F, G))).Message);
        Assert.Equal(
            $"Fingerprint `{F}` removed: the test's history stays under it.",
            Assert.Single(Run(Xp007, FingerprintChangedTests.Edited(F, null))).Message);
        IReadOnlyList<TestChange> fix = FingerprintChangedTests.DuplicateFix(out InMemoryFingerprintSearch search);
        Assert.Equal(
            $"Fingerprint changed from `{F}` to `{G}`, fixing a duplicate: `{F}` stays on `CartTests.AddsItem`.",
            Assert.Single(Run(Xp007, fix, search)).Message);
        TestFacts kept = T("AddsItem", F, line: 10);
        TestFacts old = T("AddsTwoItems", F, line: 30);
        TestFacts removed = T("AddsTwoItems", line: 30);
        FileFacts removal = File([kept, old], [kept, removed]);
        Assert.Equal(
            $"Fingerprint `{F}` removed, fixing a duplicate: it stays on `CartTests.AddsItem`.",
            Assert.Single(Run(Xp007, [Modified(removal, old, removed), Unchanged(removal, kept)])).Message);

        // XP008.
        Assert.Equal(
            "No fingerprint, so a rename loses this test's history; run `xping fingerprint add`.",
            Assert.Single(Run(Xp008, FingerprintChangedTests.Edited(null, null))).Message);
    }

    [Fact]
    public void TwoCopiesGetTwoIds()
    {
        TestFacts original = T("AddsItem", F, line: 10);
        TestFacts first = T("AddsTwoItems", F, line: 30);
        TestFacts second = T("AddsThreeItems", F, line: 50);
        FileFacts file = File([original], [original, first, second]);

        IReadOnlyList<Finding> findings = Run(Xp006, [Unchanged(file, original), Added(file, first), Added(file, second)]);

        Assert.Equal(2, findings.Count);
        Assert.NotEqual(findings[0].Id, findings[1].Id);
        Assert.Equal(findings[0].Subject.Anchor, findings[1].Subject.Anchor);
    }

    [Fact]
    public void FingerprintsAreQuoted()
    {
        const string value = "a`b\nc\u0007d";
        IReadOnlyList<TestChange> changes = FingerprintChangedTests.Edited(value, G);

        Finding finding = Assert.Single(Run(Xp007, changes));

        string quoted = FindingText.Quote(value);
        Assert.Equal("``a`b c d``", quoted);
        Assert.Equal($"Fingerprint changed from {quoted} to `{G}`: the test's history stays under the old one.", finding.Message);
        Assert.Equal(value, Item(finding, "fingerprintChanged").Data["oldFingerprint"].TextValue);
    }

    [Theory]
    [InlineData(0.929, 92)]
    [InlineData(0.29, 29)]
    [InlineData(0.999, 99)]
    [InlineData(1.0, 100)]
    public void TheScoreIsRoundedDown(double score, long percent)
    {
        Assert.Equal(percent, FingerprintText.Percent(score));

        TestFacts old = T("AddsItem", F);
        TestFacts @new = T("AddsOneItem", G);
        FileFacts file = File([old], [@new]);
        Finding finding = Assert.Single(Run(Xp007, [Pair(TestChangeKind.Renamed, Base(file, old), Head(file, @new), TestPairing.Body, score)]));
        Assert.EndsWith($", {percent} % similar.", Item(finding, "testPaired").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AUseNameIsTheLastTwoPartsInCSharpAndTheWholeNameElsewhere()
    {
        Assert.Equal("CartTests.AddsItem", FingerprintText.UseName("Acme.Tests.CartTests.AddsItem", "csharp"));
        Assert.Equal("AddsItem", FingerprintText.UseName("AddsItem", "csharp"));
        Assert.Equal("cart > adds.item", FingerprintText.UseName("cart > adds.item", "typescript"));
    }
}
