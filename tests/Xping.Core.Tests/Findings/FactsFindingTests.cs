// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Findings;

public sealed class FactsFindingTests
{
    [Fact]
    public void AFactsFindingUsesTheDeclarationKey()
    {
        TestFacts fingerprinted = Test("Shop.Tests.CartTests.AddsItem", "cart-adds");
        TestFacts plain = Test("Shop.Tests.CartTests.RemovesItem", line: 30);
        TestFacts inherited = Test("Shop.Tests.CartTestsBase.Clears", line: 50, concreteClasses: ["Shop.Tests.SqlCartTests"]);
        FileFacts file = File("tests/CartTests.cs", FileChangeStatus.Added, @new: [fingerprinted, plain, inherited]);

        TestSubject a = TestSubject.From(Added(file, fingerprinted));
        TestSubject b = TestSubject.From(Added(file, plain));
        TestSubject c = TestSubject.From(Added(file, inherited));

        Assert.Equal("fp:cart-adds", a.Key);
        Assert.Equal("cart-adds", a.Fingerprint);
        Assert.Equal("fqn:Shop.Tests.CartTests.RemovesItem", b.Key);
        Assert.Equal("fqn:Shop.Tests.CartTestsBase.Clears", c.Key);
        Assert.Equal("Shop.Tests.CartTestsBase.Clears", c.Name);
        foreach (TestSubject subject in new[] { a, b, c })
        {
            Assert.Equal(SubjectOrigin.Facts, subject.Origin);
            Assert.Null(subject.CaseId);
            Assert.DoesNotContain('@', subject.Key);
            Assert.DoesNotContain('#', subject.Key);
        }
    }

    [Fact]
    public void ADeletedTestIsTheSubjectOnBaseAtItsOldPath()
    {
        TestFacts gone = Test("Shop.Tests.LegacyTests.Refunds");
        FileFacts file = File("tests/Core/A.cs", FileChangeStatus.Renamed, old: [gone], @new: [], oldPath: "tests/Legacy/A.cs");
        TestChange change = Deleted(file, gone);

        TestSubject subject = TestSubject.From(change);
        FindingLocation location = FindingLocation.From(change.Subject);

        Assert.Equal("fqn:Shop.Tests.LegacyTests.Refunds", subject.Key);
        Assert.Null(subject.PreviousName);
        Assert.Equal(LocationSide.Base, location.Side);
        Assert.Equal("tests/Legacy/A.cs", location.Path);
        Assert.Equal("tests/Core/A.cs", location.HeadPath);
        Assert.Equal("tests/Core/A.cs", location.PolicyPath);
        Assert.Equal(gone.Span, location.Span);
    }

    [Fact]
    public void AHeadLocationHasNoHeadPath()
    {
        TestFacts test = Test("A.B.M");
        FileFacts file = File("tests/Core/A.cs", FileChangeStatus.Renamed, old: [test], @new: [test], oldPath: "tests/Legacy/A.cs");

        FindingLocation location = FindingLocation.From(Head(file, test));

        Assert.Equal("tests/Core/A.cs", location.Path);
        Assert.Null(location.HeadPath);
    }

    [Fact]
    public void ARenamedTestSetsPreviousName()
    {
        TestFacts old = Test("Shop.Tests.CartTests.Adds");
        TestFacts renamed = Test("Shop.Tests.CartTests.AddsItem");
        FileFacts file = File("tests/CartTests.cs", old: [old], @new: [renamed]);

        TestSubject subject = TestSubject.From(Paired(TestChangeKind.Renamed, file, old, renamed));

        Assert.Equal("Shop.Tests.CartTests.AddsItem", subject.Name);
        Assert.Equal("Shop.Tests.CartTests.Adds", subject.PreviousName);
        FileFacts same = File("tests/CartTests.cs", old: [old], @new: [old]);
        Assert.Null(TestSubject.From(Paired(TestChangeKind.Modified, same, old, old)).PreviousName);
    }

    [Fact]
    public void ARenamedUnfingerprintedTestGetsANewId()
    {
        TestFacts old = Test("Shop.Tests.CartTests.Adds");
        TestFacts renamed = Test("Shop.Tests.CartTests.AddsItem");
        FileFacts file = File("tests/CartTests.cs", old: [old], @new: [renamed]);
        TestChange rename = Paired(TestChangeKind.Renamed, file, old, renamed);
        TestChange before = Paired(TestChangeKind.Modified, File("tests/CartTests.cs", old: [old], @new: [old]), old, old);

        Assert.NotEqual(Id(before, [before]), Id(rename, [rename]));

        TestFacts oldFp = Test("Shop.Tests.CartTests.Adds", "cart-adds");
        TestFacts renamedFp = Test("Shop.Tests.CartTests.AddsItem", "cart-adds");
        FileFacts fpFile = File("tests/CartTests.cs", old: [oldFp], @new: [renamedFp]);
        TestChange fpRename = Paired(TestChangeKind.Renamed, fpFile, oldFp, renamedFp);
        TestChange fpBefore = Paired(TestChangeKind.Modified, File("tests/CartTests.cs", old: [oldFp], @new: [oldFp]), oldFp, oldFp);

        Assert.Equal(Id(fpBefore, [fpBefore]), Id(fpRename, [fpRename]));
    }

    [Fact]
    public void ASharedKeyGetsADeclarationDiscriminator()
    {
        // A copied test keeps its fingerprint.
        TestFacts original = Test("Shop.Tests.CartTests.AddsItem", "cart-adds", line: 10);
        TestFacts copy = Test("Shop.Tests.CartTests.AddsItemAgain", "cart-adds", line: 30);
        FileFacts file = File("tests/CartTests.cs", FileChangeStatus.Added, @new: [original, copy]);
        TestChange[] changes = [Added(file, original), Added(file, copy)];

        FindingId first = FindingIds.ForTest(RuleIds.AssertionRemoved, changes[0].Subject, changes, null);
        FindingId second = FindingIds.ForTest(RuleIds.AssertionRemoved, changes[1].Subject, changes, "own");

        Assert.Equal("head|tests/CartTests.cs|Shop.Tests.CartTests.AddsItem|1", first.Discriminator);
        Assert.Equal("head|tests/CartTests.cs|Shop.Tests.CartTests.AddsItemAgain|1\nown", second.Discriminator);
        Assert.Equal(FindingIds.Hash(RuleIds.AssertionRemoved, "fp:cart-adds", first.Discriminator), first.Value);

        // NUnit overloads share an FQN; the position in source order tells them apart.
        TestFacts overloadB = Test("Shop.Tests.CartTests.Adds", line: 30);
        TestFacts overloadA = Test("Shop.Tests.CartTests.Adds", line: 10);
        FileFacts overloads = File("tests/CartTests.cs", FileChangeStatus.Added, @new: [overloadB, overloadA]);
        TestChange[] overloadChanges = [Added(overloads, overloadB), Added(overloads, overloadA)];

        Assert.Equal(
            "head|tests/CartTests.cs|Shop.Tests.CartTests.Adds|2",
            FindingIds.ForTest(RuleIds.AssertionRemoved, overloadChanges[0].Subject, overloadChanges, null).Discriminator);
        Assert.Equal(
            "head|tests/CartTests.cs|Shop.Tests.CartTests.Adds|1",
            FindingIds.ForTest(RuleIds.AssertionRemoved, overloadChanges[1].Subject, overloadChanges, null).Discriminator);
    }

    [Fact]
    public void AnUnsharedKeyHasNoDeclarationPart()
    {
        TestFacts a = Test("Shop.Tests.CartTests.A", "fp-a", line: 10);
        TestFacts b = Test("Shop.Tests.CartTests.B", "fp-b", line: 30);
        FileFacts file = File("tests/CartTests.cs", FileChangeStatus.Added, @new: [a, b]);
        TestChange[] changes = [Added(file, a), Added(file, b)];

        Assert.Null(FindingIds.ForTest(RuleIds.AssertionRemoved, changes[0].Subject, changes, null).Discriminator);
        Assert.Equal("own", FindingIds.ForTest(RuleIds.AssertionRemoved, changes[0].Subject, changes, "own").Discriminator);
    }

    [Fact]
    public void AModifiedTestIsNotSharedWithItsOldVersion()
    {
        TestFacts old = Test("Shop.Tests.CartTests.Adds", "cart-adds", line: 10);
        TestFacts @new = Test("Shop.Tests.CartTests.Adds", "cart-adds", line: 12);
        FileFacts file = File("tests/CartTests.cs", old: [old], @new: [@new]);
        TestChange[] changes = [Paired(TestChangeKind.Modified, file, old, @new)];

        Assert.Null(FindingIds.ForTest(RuleIds.AssertionRemoved, changes[0].Subject, changes, null).Discriminator);
    }

    [Fact]
    public void AMergeIsOneSubjectVersion()
    {
        TestFacts left = Test("Shop.Tests.CartTests.AddsOne", "cart-adds", line: 10);
        TestFacts right = Test("Shop.Tests.CartTests.AddsTwo", "cart-adds", line: 30);
        TestFacts merged = Test("Shop.Tests.CartTests.Adds", "cart-adds", line: 10);
        FileFacts file = File("tests/CartTests.cs", old: [left, right], @new: [merged]);
        TestChange[] changes = [Paired(TestChangeKind.Merged, file, left, merged), Paired(TestChangeKind.Merged, file, right, merged)];

        Assert.Null(FindingIds.ForTest(RuleIds.AssertionRemoved, changes[0].Subject, changes, null).Discriminator);
    }

    [Fact]
    public void BothChangesOfAMergeGiveOneSubjectWithoutAPreviousName()
    {
        TestFacts left = Test("Shop.Tests.CartTests.AddsOne", "cart-adds", line: 10);
        TestFacts right = Test("Shop.Tests.CartTests.AddsTwo", "cart-adds", line: 30);
        TestFacts merged = Test("Shop.Tests.CartTests.Adds", "cart-adds", line: 10);
        FileFacts file = File("tests/CartTests.cs", old: [left, right], @new: [merged]);

        TestSubject first = TestSubject.From(Paired(TestChangeKind.Merged, file, left, merged));
        TestSubject second = TestSubject.From(Paired(TestChangeKind.Merged, file, right, merged));

        Assert.Equal(first, second);
        Assert.Null(first.PreviousName);
    }

    [Fact]
    public void ADeletedAndAnAddedTestWithOneFingerprintAreShared()
    {
        TestFacts gone = Test("Shop.Tests.OldCartTests.Adds", "cart-adds");
        TestFacts added = Test("Shop.Tests.CartTests.Adds", "cart-adds");
        FileFacts oldFile = File("tests/OldCartTests.cs", FileChangeStatus.Deleted, old: [gone]);
        FileFacts newFile = File("tests/CartTests.cs", FileChangeStatus.Added, @new: [added]);
        TestChange[] changes = [Deleted(oldFile, gone), Added(newFile, added)];

        FindingId deleted = FindingIds.ForTest(RuleIds.TestSkipped, changes[0].Subject, changes, null);
        FindingId addedId = FindingIds.ForTest(RuleIds.TestSkipped, changes[1].Subject, changes, null);

        Assert.Equal("base|tests/OldCartTests.cs|Shop.Tests.OldCartTests.Adds|1", deleted.Discriminator);
        Assert.Equal("head|tests/CartTests.cs|Shop.Tests.CartTests.Adds|1", addedId.Discriminator);
        Assert.NotEqual(deleted.Value, addedId.Value);
    }

    private static string Id(TestChange change, IReadOnlyList<TestChange> changes) =>
        FindingIds.ForTest(RuleIds.AssertionRemoved, change.Subject, changes, null).Value;
}
