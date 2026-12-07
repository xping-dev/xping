// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Rules;

public sealed class ChangeGroupsTests
{
    private const string Path = "tests/FeeTests.cs";

    [Fact]
    public void APairIsAGroupOfOne()
    {
        TestFacts old = RuleSamples.Test("A.Fee", line: 10);
        TestFacts @new = RuleSamples.Test("A.Fee", line: 12);
        FileFacts file = RuleSamples.File(Path, old: [old], @new: [@new]);
        TestChange change = RuleSamples.Paired(TestChangeKind.Modified, file, old, @new);

        ChangeGroup group = Assert.Single(ChangeGroups.Of([change]));

        Assert.Same(change, group.Primary);
        Assert.Equal([change.Old!], group.Old);
        Assert.Equal([change.New!], group.New);
    }

    [Fact]
    public void ASplitIsOneGroupOnItsPrimaryChange()
    {
        (FileFacts file, TestChange[] pieces) = Split();

        ChangeGroup group = Assert.Single(ChangeGroups.Of(pieces));

        Assert.Same(pieces[1], group.Primary);
        Assert.Equal([pieces[0].Old!], group.Old);
        Assert.Equal(["A.FeeLow", "A.FeeHigh"], group.New.Select(v => v.Test.Name));
        Assert.All(group.New, v => Assert.Same(file, v.File));
    }

    [Fact]
    public void AMergeIsOneGroupWhateverItsChangeOrder()
    {
        TestFacts first = RuleSamples.Test("A.FeeLow", line: 10);
        TestFacts second = RuleSamples.Test("A.FeeHigh", line: 30);
        TestFacts merged = RuleSamples.Test("A.Fee", line: 10);
        FileFacts file = RuleSamples.File(Path, old: [first, second], @new: [merged]);
        TestChange a = Merged(file, first, merged);
        TestChange b = Merged(file, second, merged);

        ChangeGroup forward = Assert.Single(ChangeGroups.Of([a, b]));
        ChangeGroup backward = Assert.Single(ChangeGroups.Of([b, a]));

        Assert.Same(a, forward.Primary);
        Assert.Same(a, backward.Primary);
        Assert.Equal(["A.FeeLow", "A.FeeHigh"], forward.Old.Select(v => v.Test.Name));
        Assert.Equal(forward.Old, backward.Old);
        Assert.Equal([a.New!], forward.New);
    }

    [Fact]
    public void AddedAndDeletedAreInNoGroup()
    {
        TestFacts gone = RuleSamples.Test("A.Gone", line: 10);
        TestFacts added = RuleSamples.Test("A.Added", line: 10);
        FileFacts file = RuleSamples.File(Path, old: [gone], @new: [added]);

        Assert.Empty(ChangeGroups.Of([RuleSamples.Deleted(file, gone), RuleSamples.Added(file, added)]));
    }

    [Fact]
    public void GroupsDoNotDependOnInputOrder()
    {
        TestFacts x = RuleSamples.Test("A.X", line: 50);
        TestFacts y = RuleSamples.Test("A.Y", line: 70);
        FileFacts other = RuleSamples.File("tests/Other.cs", old: [x, y], @new: [x, y]);
        (_, TestChange[] pieces) = Split();
        TestChange[] changes =
        [
            RuleSamples.Paired(TestChangeKind.Modified, other, y, y),
            pieces[1],
            RuleSamples.Paired(TestChangeKind.Modified, other, x, x),
            pieces[0],
        ];

        IReadOnlyList<ChangeGroup> forward = ChangeGroups.Of(changes);
        IReadOnlyList<ChangeGroup> backward = ChangeGroups.Of([.. changes.Reverse()]);

        Assert.Equal(["A.Fee", "A.X", "A.Y"], forward.Select(g => g.Primary.Subject.Test.Name == "A.FeeHigh" ? "A.Fee" : g.Primary.Subject.Test.Name));
        Assert.Equal(forward.Select(g => g.Primary), backward.Select(g => g.Primary));
        Assert.Equal(forward.Select(g => g.New.Count), backward.Select(g => g.New.Count));
    }

    // A.Fee split into A.FeeLow (line 10) and A.FeeHigh (line 30); the second piece is primary.
    private static (FileFacts File, TestChange[] Pieces) Split()
    {
        TestFacts old = RuleSamples.Test("A.Fee", line: 10);
        TestFacts low = RuleSamples.Test("A.FeeLow", line: 10);
        TestFacts high = RuleSamples.Test("A.FeeHigh", line: 30);
        FileFacts file = RuleSamples.File(Path, old: [old], @new: [low, high]);
        TestVersion before = RuleSamples.Base(file, old);
        return (file,
        [
            new TestChange(TestChangeKind.Split, before, RuleSamples.Head(file, low), TestPairing.Containment, 0.9, isPrimary: false),
            new TestChange(TestChangeKind.Split, before, RuleSamples.Head(file, high), TestPairing.Containment, 0.9, isPrimary: true),
        ]);
    }

    private static TestChange Merged(FileFacts file, TestFacts old, TestFacts @new) =>
        new(TestChangeKind.Merged, new TestVersion(file, LocationSide.Base, old), new TestVersion(file, LocationSide.Head, @new), TestPairing.Containment, 0.9);
}
