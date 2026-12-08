// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.Fingerprints.Fp;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>XP007 (Spec 033 §6).</summary>
public sealed class FingerprintChangedTests
{
    [Fact]
    public void SameNameNewFingerprintFires()
    {
        Finding finding = Assert.Single(Run(Xp007, Edited(F, G)));

        Assert.Null(finding.Ceiling);
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Equal($"Fingerprint changed from `{F}` to `{G}`: the test's history stays under the old one.", finding.Message);
        Assert.Equal(["fingerprintChanged", "testPaired"], Kinds(finding));
        Evidence changed = Item(finding, "fingerprintChanged");
        Assert.Equal(("changed", F, G), (changed.Data["change"].TextValue, changed.Data["oldFingerprint"].TextValue, changed.Data["newFingerprint"].TextValue));
        Assert.Equal((0L, false), (changed.Data["others"].WholeNumberValue, changed.Data["duplicateFix"].BooleanValue));
        Evidence paired = Item(finding, "testPaired");
        Assert.Equal("Same test name as before.", paired.Text);
        Assert.Equal(["pairedBy"], paired.Data.Keys);
        Assert.Equal([LocationSide.Head, LocationSide.Base], finding.Locations.Select(l => l.Side));
    }

    [Fact]
    public void AClassRenameWithANewFingerprintFires()
    {
        TestFacts old = T("AddsItem", F, type: "OldTests");
        TestFacts @new = T("AddsItem", G);
        FileFacts file = File([old], [@new]);

        Finding finding = Assert.Single(Run(Xp007, [Pair(TestChangeKind.Renamed, Base(file, old), Head(file, @new), TestPairing.Name)]));

        Evidence paired = Item(finding, "testPaired");
        Assert.Equal("Paired with `OldTests.AddsItem` by method name after a class rename.", paired.Text);
        Assert.Equal(("name", "Acme.Tests.OldTests.AddsItem"), (paired.Data["pairedBy"].TextValue, paired.Data["previousName"].TextValue));
    }

    [Fact]
    public void ABodyPairWithANewFingerprintFires()
    {
        TestFacts old = T("AddsItem", F);
        TestFacts @new = T("AddsOneItem", G);
        FileFacts file = File([old], [@new]);

        Finding finding = Assert.Single(Run(Xp007, [Pair(TestChangeKind.Renamed, Base(file, old), Head(file, @new), TestPairing.Body, 0.92)]));

        Evidence paired = Item(finding, "testPaired");
        Assert.Equal("Paired with `CartTests.AddsItem` by body, 92 % similar.", paired.Text);
        Assert.Equal(("body", 0.92), (paired.Data["pairedBy"].TextValue, paired.Data["score"].NumberValue));
    }

    [Fact]
    public void ARemovedFingerprintFires()
    {
        Finding finding = Assert.Single(Run(Xp007, Edited(F, null)));

        Assert.Equal($"Fingerprint `{F}` removed: the test's history stays under it.", finding.Message);
        Evidence changed = Item(finding, "fingerprintChanged");
        Assert.Equal("removed", changed.Data["change"].TextValue);
        Assert.False(changed.Data.ContainsKey("newFingerprint"));
        Assert.Equal($"Fingerprint `{F}` removed.", changed.Text);
    }

    [Fact]
    public void AContainmentPairNeverFires()
    {
        TestFacts old = T("Checkout", F);
        TestFacts successor = T("Checkout", F) with { Parameterized = true };
        TestFacts part = T("CheckoutWithCoupon", G, line: 30);
        FileFacts file = File([old], [successor, part]);
        TestVersion before = Base(file, old);

        Assert.Empty(Run(Xp007,
        [
            Pair(TestChangeKind.Split, before, Head(file, successor), TestPairing.Name),
            Pair(TestChangeKind.Split, before, Head(file, part), TestPairing.Containment, 0.8, isPrimary: false),
        ]));
    }

    [Fact]
    public void AFingerprintPairNeverFires()
    {
        TestFacts old = T("AddsItem", F);
        TestFacts @new = T("AddsOneItem", F);
        FileFacts file = File([old], [@new]);

        Assert.Empty(Run(Xp007, [Pair(TestChangeKind.Renamed, Base(file, old), Head(file, @new), TestPairing.Fingerprint)]));
    }

    [Fact]
    public void AddingAFingerprintIsAdoption()
    {
        IReadOnlyList<TestChange> changes = Edited(null, G);

        Assert.Empty(Run(Xp007, changes));
        Assert.Empty(Run(Xp008, changes));
        Assert.Empty(Run(Xp006, changes));
    }

    [Fact]
    public void AnAmbiguousCandidateNeverFires()
    {
        TestFacts old = T("AddsItem", F);
        TestFacts @new = T("AddsOneItem", G);
        TestFacts nearCopy = T("AddsTwoItems", H, line: 30);
        FileFacts file = File([old], [@new, nearCopy]);
        TestChange deleted = new(TestChangeKind.Deleted, Base(file, old), null, ambiguousWith: [Head(file, @new), Head(file, nearCopy)]);

        Assert.Empty(Run(Xp007, [deleted, Added(file, @new), Added(file, nearCopy)]));
    }

    [Fact]
    public void ADuplicateFixIsInfo()
    {
        Finding finding = Assert.Single(Run(Xp007, DuplicateFix(out InMemoryFingerprintSearch search), search));

        Assert.Equal(PolicyLevel.Info, finding.Ceiling);
        Assert.Equal($"Fingerprint changed from `{F}` to `{G}`, fixing a duplicate: `{F}` stays on `CartTests.AddsItem`.", finding.Message);
        Evidence changed = Item(finding, "fingerprintChanged");
        Assert.Equal((1L, true), (changed.Data["others"].WholeNumberValue, changed.Data["duplicateFix"].BooleanValue));
        Assert.Equal(["fingerprintChanged", "testPaired", "fingerprintUse"], Kinds(finding));
        Assert.False(Item(finding, "fingerprintUse").Data["inDiff"].BooleanValue);
    }

    [Fact]
    public void AUseInAnUnseenChangedFileIsNotEstablished()
    {
        IReadOnlyList<TestChange> changes = Edited(F, G);

        // OrderTests.cs changed, but the diff shows none of its tests (a capped side, §2).
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch().Add(F, Other, "Acme.Tests.OrderTests.AddsItem", 10);
        IReadOnlyList<ChangedFile> files = [.. ChangedFiles(changes), Changed(File([], [], Other))];

        Finding finding = Assert.Single(Run(Xp007, changes, search, files));

        Assert.Null(finding.Ceiling);
        Assert.False(Item(finding, "fingerprintChanged").Data["duplicateFix"].BooleanValue);
        Assert.Equal(1, Item(finding, "fingerprintChanged").Data["others"].WholeNumberValue);

        // The same use outside the change set is established.
        Assert.Equal(PolicyLevel.Info, Assert.Single(Run(Xp007, changes, search)).Ceiling);
    }

    [Fact]
    public void ATooCommonValueGatesXP007AndSkipsXP006()
    {
        TestFacts original = T("AddsItem", F);
        TestFacts old = T("AddsTwoItems", F, line: 30);
        TestFacts @new = T("AddsTwoItems", G, line: 30);
        TestFacts copy = T("AddsThreeItems", F, line: 50);
        FileFacts file = File([original, old], [original, @new, copy]);
        TestChange[] changes = [Unchanged(file, original), Modified(file, old, @new), Added(file, copy)];
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch().TooCommon(F);

        Finding xp007 = Assert.Single(Run(Xp007, changes, search));
        Assert.Null(xp007.Ceiling);
        Assert.Empty(Run(Xp006, changes, search));
    }

    [Fact]
    public void ALosingCommentMarkerIsNoFix()
    {
        // OrderTests.AddsItem has F only in a comment next to a native marker with another value.
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch()
            .Add(F, Other, "Acme.Tests.OrderTests.AddsItem", 10, resolved: false);

        Finding finding = Assert.Single(Run(Xp007, Edited(F, G), search));

        Assert.Null(finding.Ceiling);
        Assert.Equal(1, Item(finding, "fingerprintChanged").Data["others"].WholeNumberValue);
    }

    [Fact]
    public void TheFixNamesAnEstablishedUse()
    {
        // An introduced copy sorts first by path; the established use outside the change set is named.
        TestFacts old = T("AddsItem", F, line: 10);
        TestFacts @new = T("AddsItem", G, line: 10);
        TestFacts copy = T("AddsItem", F, line: 10, type: "BasketTests");
        FileFacts file = File([old], [@new]);
        FileFacts copies = File(null, [copy], "tests/Acme.Tests/BasketTests.cs", status: FileChangeStatus.Added);
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch()
            .Add(F, copies.Path, copy.Name, 10)
            .Add(F, "tests/Acme.Tests/ZooTests.cs", "Acme.Tests.ZooTests.AddsItem", 7);

        IReadOnlyList<Finding> findings = Run(Xp007, [Modified(file, old, @new), Added(copies, copy)], search);

        Finding finding = Assert.Single(findings);
        Assert.Equal(PolicyLevel.Info, finding.Ceiling);
        Assert.Equal(1, Item(finding, "fingerprintChanged").Data["others"].WholeNumberValue - 1);

        // Two GUIDs and a name pass 200 code units: the sentence is cut after the name.
        Assert.StartsWith($"Fingerprint changed from `{F}` to `{G}`, fixing a duplicate: `{F}` stays on `ZooTests.AddsItem`", finding.Message, StringComparison.Ordinal);
        Assert.Equal(
            ["Acme.Tests.ZooTests.AddsItem", "Acme.Tests.BasketTests.AddsItem"],
            finding.Evidence.Where(e => e.Kind == "fingerprintUse").Select(e => e.Data["name"].TextValue));
        Assert.Equal(
            [false, true],
            finding.Evidence.Where(e => e.Kind == "fingerprintUse").Select(e => e.Data["inDiff"].BooleanValue));
    }

    [Fact]
    public void AUseOfADisabledHeadTestIsDropped()
    {
        TestFacts original = T("AddsItem", F);
        TestFacts disabled = original.Disabled();
        TestFacts old = T("AddsTwoItems", F, line: 30);
        TestFacts @new = T("AddsTwoItems", G, line: 30);
        FileFacts file = File([original, old], [disabled, @new]);

        // The reader can't tell the original lost its test attribute.
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch().Add(F, Cart, original.Name, 10);

        Finding finding = Assert.Single(Run(Xp007, [Modified(file, original, disabled), Modified(file, old, @new)], search));

        Assert.Null(finding.Ceiling);
        Assert.Equal(0, Item(finding, "fingerprintChanged").Data["others"].WholeNumberValue);
    }

    [Fact]
    public void AValueMovedOnlyToIntroducedTestsIsNoFix()
    {
        // Base A(F), B(F); head A(H), B(G) and a new C(F) (§6.2).
        TestFacts oldA = T("A", F, line: 10);
        TestFacts oldB = T("B", F, line: 30);
        TestFacts newA = T("A", H, line: 10);
        TestFacts newB = T("B", G, line: 30);
        TestFacts c = T("C", F, line: 50);
        FileFacts file = File([oldA, oldB], [newA, newB, c]);
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch().Add(F, Cart, c.Name, 50);

        IReadOnlyList<Finding> findings = Run(Xp007, [Modified(file, oldA, newA), Modified(file, oldB, newB), Added(file, c)], search);

        Assert.Equal(["A", "B"], Subjects(findings));
        Assert.All(findings, f => Assert.Null(f.Ceiling));
        Assert.All(findings, f => Assert.True(Item(f, "fingerprintUse").Data["inDiff"].BooleanValue));
    }

    [Fact]
    public void ACopyThatKeepsTheOldValueIsStillXP006()
    {
        // The duplicate fix leaves F on AddsItem, and a new copy takes F too.
        IReadOnlyList<TestChange> fix = DuplicateFix(out InMemoryFingerprintSearch search);
        TestFacts copy = T("AddsThreeItems", F);
        FileFacts copies = File(null, [copy], "tests/Acme.Tests/BasketTests.cs", status: FileChangeStatus.Added);
        search.Add(F, copies.Path, copy.Name, 10);
        TestChange[] changes = [.. fix, Added(copies, copy)];

        Assert.Equal(PolicyLevel.Info, Assert.Single(Run(Xp007, changes, search)).Ceiling);
        Finding duplicated = Assert.Single(Run(Xp006, changes, search));
        Assert.Equal(["AddsThreeItems"], Subjects([duplicated]));
        Assert.Null(duplicated.Ceiling);
    }

    [Fact]
    public void ADisabledSideIsIgnored()
    {
        TestFacts old = T("AddsItem", F);
        TestFacts @new = T("AddsItem", G);
        FileFacts disabledBefore = File([old.Disabled()], [@new]);
        FileFacts disabledAfter = File([old], [@new.Disabled()]);

        Assert.Empty(Run(Xp007, [Modified(disabledBefore, old.Disabled(), @new)]));
        Assert.Empty(Run(Xp007, [Modified(disabledAfter, old, @new.Disabled())]));
    }

    // One test, the same name on both sides, its fingerprint edited.
    internal static IReadOnlyList<TestChange> Edited(string? old, string? @new)
    {
        TestFacts before = T("AddsItem", old);
        TestFacts after = T("AddsItem", @new) with { Parameterized = true };
        return [Modified(File([before], [after]), before, after)];
    }

    // Base AddsItem(F), AddsTwoItems(F); head AddsItem(F) untouched, AddsTwoItems(G).
    internal static IReadOnlyList<TestChange> DuplicateFix(out InMemoryFingerprintSearch search)
    {
        TestFacts original = T("AddsItem", F, line: 10);
        TestFacts old = T("AddsTwoItems", F, line: 30);
        TestFacts @new = T("AddsTwoItems", G, line: 30);
        FileFacts file = File([original, old], [original, @new]);
        search = new InMemoryFingerprintSearch().Add(F, Cart, original.Name, 10).Add(G, Cart, @new.Name, 30);
        return [Modified(file, old, @new), Unchanged(file, original)];
    }
}
