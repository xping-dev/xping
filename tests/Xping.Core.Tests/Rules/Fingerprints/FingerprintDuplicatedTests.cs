// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.Fingerprints.Fp;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>XP006 (Spec 033 §5).</summary>
public sealed class FingerprintDuplicatedTests
{
    [Fact]
    public void ACopiedTestFiresAtWarn()
    {
        Finding finding = Assert.Single(Copy());

        Assert.Equal(["AddsTwoItems"], Subjects([finding]));
        Assert.Null(finding.Ceiling);
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Equal($"Fingerprint `{F}` is also on `CartTests.AddsItem`.", finding.Message);
        Assert.Equal(["fingerprintDuplicated", "fingerprintUse"], Kinds(finding));
        Evidence duplicated = Item(finding, "fingerprintDuplicated");
        Assert.Equal((F, 1L, false), (duplicated.Data["fingerprint"].TextValue, duplicated.Data["others"].WholeNumberValue, duplicated.Data["kept"].BooleanValue));
        Evidence use = Item(finding, "fingerprintUse");
        Assert.Equal("Acme.Tests.CartTests.AddsItem", use.Data["name"].TextValue);
        Assert.False(use.Data["inDiff"].BooleanValue);
        Assert.Equal([LocationSide.Head, LocationSide.Head], finding.Locations.Select(l => l.Side));
        Assert.Equal([30, 10], finding.Locations.Select(l => l.Span!.Line));
    }

    [Fact]
    public void ItsUntouchedOriginalIsSilent() =>
        Assert.DoesNotContain("AddsItem", Subjects(Copy()));

    [Fact]
    public void AnEditedOriginalFiresAtInfo()
    {
        TestFacts original = T("AddsItem", F);
        TestFacts edited = original with { Parameterized = true };
        TestFacts copy = T("AddsTwoItems", F, line: 30);
        FileFacts file = File([original], [edited, copy]);
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch()
            .Add(F, Cart, edited.Name, 10).Add(F, Cart, copy.Name, 30);

        IReadOnlyList<Finding> findings = Run(Xp006, [Modified(file, original, edited), Added(file, copy)], search);

        Finding kept = On(findings, "AddsItem");
        Assert.Equal(PolicyLevel.Info, kept.Ceiling);
        Assert.Equal($"Fingerprint `{F}` is also on `CartTests.AddsTwoItems`; this test already had it.", kept.Message);
        Assert.True(Item(kept, "fingerprintDuplicated").Data["kept"].BooleanValue);
        Assert.True(Item(kept, "fingerprintUse").Data["inDiff"].BooleanValue);
        Assert.Null(On(findings, "AddsTwoItems").Ceiling);
    }

    [Fact]
    public void APreExistingDuplicateOnAnEditedTestIsInfo()
    {
        TestFacts old = T("AddsItem", F);
        TestFacts @new = old with { Parameterized = true };
        FileFacts file = File([old], [@new]);
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch()
            .Add(F, Cart, @new.Name, 10).Add(F, Other, "Acme.Tests.OrderTests.AddsItem", 12);

        Finding finding = Assert.Single(Run(Xp006, [Modified(file, old, @new)], search));

        Assert.Equal(PolicyLevel.Info, finding.Ceiling);
        Assert.Equal(
            $"Fingerprint `{F}` is also on 1 other test; this test had it before this change.",
            Item(finding, "fingerprintDuplicated").Text);
    }

    [Fact]
    public void ADuplicateOutsideTheDiffIsFound()
    {
        TestFacts added = T("AddsItem", F);
        FileFacts file = File(null, [added], status: FileChangeStatus.Added);
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch()
            .Add(F, Cart, added.Name, 10).Add(F, Other, "Acme.Tests.OrderTests.Places", 42);

        Finding finding = Assert.Single(Run(Xp006, [Added(file, added)], search));

        Assert.Equal($"Fingerprint `{F}` is also on `OrderTests.Places`.", finding.Message);
        Assert.Equal(
            "`OrderTests.Places` in `tests/Acme.Tests/OrderTests.cs` line 42 has the same fingerprint.",
            Item(finding, "fingerprintUse").Text);
    }

    [Fact]
    public void ADuplicateInTheDiffIsFoundWithoutTheSearch()
    {
        // No reader for TypeScript: the search finds nothing, the facts are the only uses (§4.3).
        TestFacts first = RuleSamples.Test("cart adds item", F);
        TestFacts second = RuleSamples.Test("order adds item", F);
        FileFacts cart = File(null, [first], "tests/cart.test.ts", "typescript", FileChangeStatus.Added);
        FileFacts order = File(null, [second], "tests/order.test.ts", "typescript", FileChangeStatus.Added);

        IReadOnlyList<Finding> findings = Run(Xp006, [Added(cart, first), Added(order, second)]);

        Assert.Equal(2, findings.Count);
        Assert.Contains(findings, f => f.Message == $"Fingerprint `{F}` is also on `order adds item`.");
        Assert.Contains(findings, f => f.Message == $"Fingerprint `{F}` is also on `cart adds item`.");
    }

    [Fact]
    public void ASplitPartCopyingTheFingerprintFiresAtWarn()
    {
        TestFacts old = T("Checkout", F);
        TestFacts successor = T("Checkout", F, line: 10) with { Parameterized = true };
        TestFacts part = T("CheckoutWithCoupon", F, line: 30);
        FileFacts file = File([old], [successor, part]);
        TestVersion before = Base(file, old);
        TestChange[] changes =
        [
            Pair(TestChangeKind.Split, before, Head(file, successor), TestPairing.Name),
            Pair(TestChangeKind.Split, before, Head(file, part), TestPairing.Containment, 0.8, isPrimary: false),
        ];

        IReadOnlyList<Finding> findings = Run(Xp006, changes);

        Assert.Null(On(findings, "CheckoutWithCoupon").Ceiling);
        Assert.Equal(PolicyLevel.Info, On(findings, "Checkout").Ceiling);
    }

    [Fact]
    public void TwinDeclarationsAreOneTest()
    {
        // One method in two #if branches: one path and name, so one test (§5.1).
        TestFacts first = T("AddsItem", F, line: 10);
        TestFacts twin = T("AddsItem", F, line: 30);
        FileFacts file = File(null, [first, twin], status: FileChangeStatus.Added);
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch()
            .Add(F, Cart, first.Name, 10).Add(F, Cart, twin.Name, 30);

        Assert.Empty(Run(Xp006, [Added(file, first), Added(file, twin)], search));
    }

    [Fact]
    public void AnUnchangedTestCountsAsAUse()
    {
        // The search finds nothing; the unchanged original in the diff is still a use.
        Finding finding = Assert.Single(Copy(new InMemoryFingerprintSearch()));

        Assert.Equal("Acme.Tests.CartTests.AddsItem", Item(finding, "fingerprintUse").Data["name"].TextValue);
    }

    [Fact]
    public void ADisabledTestIsNotAUse()
    {
        TestFacts original = T("AddsItem", F);
        TestFacts disabled = original.Disabled();
        TestFacts copy = T("AddsTwoItems", F, line: 30);
        FileFacts file = File([original], [disabled, copy]);

        // The reader sees one file and lists the disabled test: the rule drops it (§4.3).
        InMemoryFingerprintSearch search = new InMemoryFingerprintSearch()
            .Add(F, Cart, original.Name, 10).Add(F, Cart, copy.Name, 30);

        Assert.Empty(Run(Xp006, [Modified(file, original, disabled), Added(file, copy)], search));
    }

    [Fact]
    public void ADisabledTestIsNotJudged()
    {
        TestFacts original = T("AddsItem", F);
        TestFacts copy = T("AddsTwoItems", F, line: 30);
        TestFacts disabledCopy = copy.Disabled();
        FileFacts file = File([original], [original, disabledCopy]);

        Assert.Empty(Run(Xp006, [Unchanged(file, original), Added(file, disabledCopy)]));
    }

    [Fact]
    public void AtMostTenUsesAreCited()
    {
        TestFacts added = T("AddsItem", F);
        FileFacts file = File(null, [added], status: FileChangeStatus.Added);
        InMemoryFingerprintSearch search = new();
        for (int i = 1; i <= 12; i++)
            search.Add(F, $"tests/Copies/Copy{i:00}Tests.cs", $"Acme.Tests.Copy{i:00}Tests.AddsItem", 10);

        Finding finding = Assert.Single(Run(Xp006, [Added(file, added)], search));

        Assert.Equal(12, Item(finding, "fingerprintDuplicated").Data["others"].WholeNumberValue);
        Assert.Equal(10, finding.Evidence.Count(e => e.Kind == "fingerprintUse"));
        Assert.Equal(11, finding.Locations.Length);
        Assert.Equal($"Fingerprint `{F}` is also on `Copy01Tests.AddsItem` (and 11 more).", finding.Message);
        Assert.Equal($"Fingerprint `{F}` is also on 12 other tests.", Item(finding, "fingerprintDuplicated").Text);
    }

    [Fact]
    public void AnUnchangedDuplicateIsNotReported()
    {
        TestFacts first = T("AddsItem", F);
        TestFacts second = T("AddsTwoItems", F, line: 30);
        FileFacts file = File([first, second], [first, second]);

        Assert.Empty(Run(Xp006, [Unchanged(file, first), Unchanged(file, second)]));
    }

    // AddsItem(F) untouched; AddsTwoItems(F) added at line 30.
    private static IReadOnlyList<Finding> Copy(InMemoryFingerprintSearch? search = null)
    {
        TestFacts original = T("AddsItem", F);
        TestFacts copy = T("AddsTwoItems", F, line: 30);
        FileFacts file = File([original], [original, copy]);
        search ??= new InMemoryFingerprintSearch().Add(F, Cart, original.Name, 10).Add(F, Cart, copy.Name, 30);
        return Run(Xp006, [Unchanged(file, original), Added(file, copy)], search);
    }
}
