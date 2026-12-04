// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.Fingerprints.Fp;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>Which tests the fingerprint rules judge (Spec 033 §2).</summary>
public sealed class JudgedTests
{
    [Fact]
    public void AnUnchangedTestIsNeverJudged()
    {
        TestFacts plain = T("AddsItem");
        TestFacts copy = T("AddsTwoItems", F, line: 30);
        TestFacts original = T("Removes", F, line: 50);
        FileFacts file = File([plain, copy, original], [plain, copy, original]);
        TestChange[] changes = [Unchanged(file, plain), Unchanged(file, copy), Unchanged(file, original)];

        Assert.All(AllRules, rule => Assert.Empty(Run(rule, changes)));
    }

    [Fact]
    public void ADisabledTestIsNeverJudged()
    {
        TestFacts old = T("AddsItem");
        TestFacts disabled = old.Disabled();
        FileFacts file = File([old], [disabled]);

        Assert.Empty(Run(Xp008, [Modified(file, old, disabled)]));
    }

    [Fact]
    public void ASkippedTestIsJudged()
    {
        TestFacts old = T("AddsItem");
        TestFacts skipped = old.Skipped();
        FileFacts file = File([old], [skipped]);

        Assert.Single(Run(Xp008, [Modified(file, old, skipped)]));
    }

    [Fact]
    public void AMergeIsOneFinding()
    {
        TestFacts first = T("AddsItem", F, line: 10);
        TestFacts second = T("AddsTwoItems", F, line: 30);
        TestFacts merged = T("AddsItems", F, line: 10);
        TestFacts other = T("Removes", F, line: 50);
        FileFacts file = File([first, second, other], [merged, other]);
        TestVersion after = Head(file, merged);
        TestChange[] changes =
        [
            Pair(TestChangeKind.Merged, Base(file, first), after, TestPairing.Containment),
            Pair(TestChangeKind.Merged, Base(file, second), after, TestPairing.Containment),
            Unchanged(file, other),
        ];

        Finding finding = Assert.Single(Run(Xp006, changes));

        Assert.Equal(["AddsItems"], Subjects([finding]));
        Assert.Null(((TestSubject)finding.Subject).PreviousName);
    }

    [Fact]
    public void ResultsDoNotDependOnInputOrder()
    {
        // Fp.Run checks three shuffles of every input list for each rule.
        TestFacts original = T("AddsItem", F, line: 10);
        TestFacts old = T("AddsTwoItems", F, line: 30);
        TestFacts @new = T("AddsTwoItems", G, line: 30);
        TestFacts copy = T("AddsThreeItems", F, line: 50);
        TestFacts plain = T("Removes", line: 70);
        FileFacts file = File([original, old], [original, @new, copy, plain]);
        TestChange[] changes = [Unchanged(file, original), Modified(file, old, @new), Added(file, copy), Added(file, plain)];

        foreach (IRule rule in AllRules)
            Assert.NotEmpty(Run(rule, changes));
    }
}
