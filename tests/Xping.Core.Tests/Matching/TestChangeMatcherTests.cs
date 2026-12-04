// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Matching;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Facts;
using Xping.Core.Tests.Rules;
using static Xping.Core.Tests.Matching.MatchingSamples;

namespace Xping.Core.Tests.Matching;

/// <summary>
/// Spec 017 §12, phase 1. Bodies are mostly <c>W("w", 1, 43)</c> (40 shingles) against
/// <see cref="Near"/> copies, so a Dice score is <c>(k − 3) / 40</c>; and <c>X</c>, <c>Y</c> of 20
/// shingles each for split and merge.
/// </summary>
public sealed class TestChangeMatcherTests
{
    private static readonly string[] Full40 = W("w", 1, 43);
    private static readonly string[] X = W("x", 1, 23);
    private static readonly string[] Y = W("y", 1, 23);
    private static readonly string[] Unrelated = W("u", 1, 23);

    /// <summary>
    /// 43 tokens (40 shingles) sharing the first <paramref name="k"/> with <see cref="Full40"/>:
    /// Dice <c>(k − 3) / 40</c> against it, and <c>(min k − 3) / 40</c> against another copy with a
    /// different <paramref name="tail"/>.
    /// </summary>
    private static string[] Near(int k, string tail) => Body(W("w", 1, k), W(tail, 1, 43 - k));

    // Stages (§4.1, §4.2).

    [Fact]
    public void AFingerprintPairsWhateverTheNameFileOrBody()
    {
        TestMatch match = Run(
            F("a.cs", [T("A.T.Old", X, "f1")], null),
            F("b.cs", null, [T("B.T.New", Unrelated, "f1")]));

        Assert.Equal(["moved a.cs:A.T.Old -> b.cs:B.T.New fingerprint -"], Lines(match));
    }

    [Fact]
    public void ACopiedFingerprintPairsNothingByFingerprint()
    {
        TestMatch match = Run(F("a.cs", [T("A", X, "f1")], [T("A", X, "f1"), T("C", Unrelated, "f1")]));

        Assert.Equal(["unchanged a.cs:A -> a.cs:A name -", "added - -> a.cs:C - -"], Lines(match));
    }

    [Fact]
    public void TheSameNameInTheSameFilePairs()
    {
        // The same test in a net48 and a net8.0 folder: each pairs in its own file, not by body.
        TestMatch match = Run(
            F("net48/a.cs", [T("A", X)], [T("A", Y)]),
            F("net8/a.cs", [T("A", Y)], [T("A", X)]));

        Assert.Equal(["modified net48/a.cs:A -> net48/a.cs:A name -", "modified net8/a.cs:A -> net8/a.cs:A name -"], Lines(match));
    }

    [Fact]
    public void TheOnlyTestLeftWithANamePairsAcrossFiles()
    {
        TestMatch match = Run(F("a.cs", [T("A", X)], []), F("b.cs", [], [T("A", Unrelated)]));

        Assert.Equal(["moved a.cs:A -> b.cs:A name -"], Lines(match));
    }

    [Fact]
    public void OverloadsPairByEqualBodies()
    {
        TestMatch match = Run(F("a.cs", [T("A", X), T("A", Y)], [T("A", Y), T("A", X)]));

        Assert.Equal(["unchanged a.cs:A -> a.cs:A name -", "unchanged a.cs:A -> a.cs:A name -"], Lines(match));
        Assert.All(match.Changes, c => Assert.Equal(c.Old!.Test.Body!.Hash, c.New!.Test.Body!.Hash));
    }

    [Fact]
    public void EqualBodiesPairInBasePathOrderOnTheBaseSide()
    {
        // The renamed file sorts first by its head path, but its base path z/Old.cs sorts last.
        TestMatch match = Run(
            F("a/New.cs", [T("A", X)], [], oldPath: "z/Old.cs"),
            F("b.cs", null, [T("A", X)]),
            F("c.cs", null, [T("A", X)]),
            F("m/Other.cs", [T("A", X)], []));

        Assert.Equal(["moved m/Other.cs:A -> b.cs:A name -", "moved z/Old.cs:A -> c.cs:A name -"], Lines(match));
    }

    [Fact]
    public void SameNameWithANewFingerprintPairsByName()
    {
        TestMatch match = Run(F("a.cs", [T("A", X, "f1")], [T("A", Unrelated, "f2")]));

        Assert.Equal(["modified a.cs:A -> a.cs:A name -"], Lines(match));
    }

    [Fact]
    public void AFingerprintMovedToAnotherTestWinsOverTheName()
    {
        TestMatch match = Run(F("a.cs", [T("A", X, "f1")], [T("A", Y), T("B", X, "f1")]));

        Assert.Equal(["added - -> a.cs:A - -", "renamed a.cs:A -> a.cs:B fingerprint -"], Lines(match));
    }

    [Fact]
    public void AClassRenamePairsByMemberName()
    {
        TestMatch match = Run(F(
            "a.cs",
            [T("Ns.FooTests.Create", Full40), T("Ns.FooTests.Update", Near(41, "a"))],
            [T("Ns.BarTests.Create", Full40), T("Ns.BarTests.Update", Near(41, "a"))]));

        Assert.Equal(
            [
                "renamed a.cs:Ns.FooTests.Create -> a.cs:Ns.BarTests.Create name -",
                "renamed a.cs:Ns.FooTests.Update -> a.cs:Ns.BarTests.Update name -",
            ],
            Lines(match));
    }

    [Fact]
    public void AMemberNamePairNeedsTheScore()
    {
        TestMatch match = Run(F("a.cs", [T("Ns.FooTests.Create", Full40)], [T("Ns.BarTests.Create", Near(34, "b"))]));

        Assert.Equal(
            ["deleted a.cs:Ns.FooTests.Create -> - - -", "added - -> a.cs:Ns.BarTests.Create - -"],
            Lines(match));
    }

    [Fact]
    public void AMemberNameIsOnlyCSharps()
    {
        // Jest names hold dots; a language without a member name skips the step.
        TestMatch match = Run(F("a.test.js", [T("Foo rounds 1.5", Full40), T("Other", Unrelated)], [T("Bar rounds 1.5", Full40)], language: "javascript"));

        Assert.Contains("renamed a.test.js:Foo rounds 1.5 -> a.test.js:Bar rounds 1.5 body 1.000", Lines(match));
    }

    [Fact]
    public void MemberNamePairingRunsAfterEveryName()
    {
        // "Bar.Create" sorts before "Foo.Create". Step 4 run per name would pair Foo.Create with
        // Bar.Create before step 2 pairs it with its namesake in b.cs.
        TestMatch match = Run(
            F("a.cs", [T("Foo.Create", Full40)], [T("Bar.Create", Full40)]),
            F("b.cs", [], [T("Foo.Create", Full40)]));

        Assert.Equal(["added - -> a.cs:Bar.Create - -", "moved a.cs:Foo.Create -> b.cs:Foo.Create name -"], Lines(match));
    }

    [Fact]
    public void NoBodyPairingNextToAnUnanalyzedFile()
    {
        TestMatch match = Run(
            F("a.cs", [T("A", Full40), T("K", X)], [T("B", Full40), T("K", X)]),
            F("b.cs", [T("Z", Y)], null, newNotAnalyzed: true));

        // No body pair, no deletion (a test may have moved into b.cs); the name pair holds.
        Assert.Equal(["added - -> a.cs:B - -", "unchanged a.cs:K -> a.cs:K name -"], Lines(match));
        Assert.Empty(match.Candidates);
    }

    // Body (§4.3).

    [Fact]
    public void ABodyPairNeedsTheScore()
    {
        Assert.Equal(
            ["renamed a.cs:A -> a.cs:B body 0.800"],
            Lines(Run(F("a.cs", [T("A", Full40)], [T("B", Near(35, "b"))]))));

        // 31 shared of 40 + 40: 0.775.
        Assert.Equal(
            ["deleted a.cs:A -> - - -", "added - -> a.cs:B - -"],
            Lines(Run(F("a.cs", [T("A", Full40)], [T("B", Near(34, "b"))]))));
    }

    [Fact]
    public void ABodyPairNeedsTheLead()
    {
        // A–B 9/10, C–B 8/10: the lead is exactly 1/10. As doubles, 0.9 − 0.8 is just under 0.1.
        TestMatch match = Run(F("a.cs", [T("A", Full40), T("C", Near(35, "c"))], [T("B", Near(39, "b"))]));

        Assert.Equal(["renamed a.cs:A -> a.cs:B body 0.900", "deleted a.cs:C -> - - -"], Lines(match));
    }

    [Fact]
    public void ACandidateLosingToAPairIsOutscoredNotAmbiguous()
    {
        TestMatch match = Run(F("a.cs", [T("A", Full40), T("C", Near(35, "c"))], [T("B", Near(39, "b"))]));

        PairingCandidate lost = Assert.Single(match.Candidates, c => c.Old.Test.Name == "C" && c.Measure == PairingMeasure.Dice);
        Assert.Equal(CandidateOutcome.Outscored, lost.Outcome);
        Assert.Equal(0.8, lost.Score, 9);
        Assert.Equal(0.9, lost.RunnerUp, 9);
        Assert.Empty(match.Changes.Single(c => c.Kind == TestChangeKind.Deleted).AmbiguousWith);
    }

    [Fact]
    public void ATestPairedByNameStillCompetesAsRunnerUp()
    {
        // D is deleted; Copy is a new copy of the untouched S, closer to S (0.95) than to D (0.85).
        TestMatch match = Run(F("a.cs", [T("S", Full40), T("D", Near(37, "d"))], [T("S", Full40), T("Copy", Near(41, "q"))]));

        Assert.Equal(["unchanged a.cs:S -> a.cs:S name -", "deleted a.cs:D -> - - -", "added - -> a.cs:Copy - -"], Lines(match));
        PairingCandidate candidate = Assert.Single(match.Candidates, c => c.Measure == PairingMeasure.Dice);
        Assert.Equal(CandidateOutcome.Outscored, candidate.Outcome);
        Assert.Equal(0.95, candidate.RunnerUp, 9);
    }

    [Fact]
    public void TiesForBestAreBrokenByPath()
    {
        // A scores 0.85 against both P (b.cs) and Q (c.cs); P is listed. Files in reverse order.
        TestMatch match = Run(
            F("r.cs", [T("R", Near(37, "v"))], null),
            F("c.cs", null, [T("Q", Near(37, "v"))]),
            F("b.cs", null, [T("P", Near(37, "p"))]),
            F("a.cs", [T("A", Full40)], null));

        Assert.Equal(
            [
                "a.cs:A@1 b.cs:P@1 Dice 0.850 0.850 Ambiguous",
                "r.cs:R@1 c.cs:Q@1 Dice 1.000 0.850 Paired",
            ],
            match.Candidates.Select(MatchingSamples.Full));
        Assert.Equal(
            ["deleted a.cs:A -> - - -", "added - -> b.cs:P - -", "moved r.cs:R -> c.cs:Q body 1.000"],
            Lines(match));
    }

    [Fact]
    public void TheLeadCountsBothSides()
    {
        // From A's side B has no rival; from B's side C scores 0.85 against A's 0.9.
        TestMatch match = Run(F("a.cs", [T("A", Full40), T("C", Near(37, "c"))], [T("B", Near(39, "b"))]));

        Assert.Equal(["deleted a.cs:A -> - - -", "added - -> a.cs:B - -", "deleted a.cs:C -> - - -"], Lines(match));
        Assert.Equal(["a.cs:B"], match.Changes[0].AmbiguousWith.Select(v => $"{v.Path}:{v.Test.Name}"));
        Assert.Empty(match.Changes[2].AmbiguousWith);
    }

    [Fact]
    public void AnAmbiguousPairIsDeletedAndAddedWithEachOther()
    {
        TestMatch match = Run(F("a.cs", [T("A", Full40)], [T("B", Full40), T("C", Full40)]));

        Assert.Equal(["deleted a.cs:A -> - - -", "added - -> a.cs:B - -", "added - -> a.cs:C - -"], Lines(match));
        Assert.Equal(["B", "C"], match.Changes[0].AmbiguousWith.Select(v => v.Test.Name));
        Assert.Equal(["A"], match.Changes[1].AmbiguousWith.Select(v => v.Test.Name));
        Assert.Equal(["A"], match.Changes[2].AmbiguousWith.Select(v => v.Test.Name));
    }

    [Fact]
    public void AnEmptyBodyNeverPairs()
    {
        TestMatch match = Run(F("a.cs", [T("A", []), T("C", null)], [T("B", []), T("D", null)]));

        Assert.All(match.Changes, c => Assert.True(c.Kind is TestChangeKind.Added or TestChangeKind.Deleted));
        Assert.Empty(match.Candidates);
    }

    [Fact]
    public void TheRenamedFixtureGivesTwoRenames()
    {
        TestMatch match = Run(FactsFixtures.Read("renamed-reformatted"));

        Assert.Equal(
            [
                "renamed tests/Acme.Billing.Tests/InvoiceNumberTests.cs:Acme.Billing.Tests.InvoiceNumberTests.Next_AfterLast_Increments -> tests/Acme.Billing.Tests/InvoiceNumberTests.cs:Acme.Billing.Tests.InvoiceNumberTests.Next_ReturnsTheFollowingNumber body 1.000",
                "renamed tests/Acme.Billing.Tests/InvoiceNumberTests.cs:Acme.Billing.Tests.InvoiceNumberTests.Format_PadsToSixDigits -> tests/Acme.Billing.Tests/InvoiceNumberTests.cs:Acme.Billing.Tests.InvoiceNumberTests.Format_PadsTheSequenceToSixDigits body 0.857",
            ],
            Lines(match));
        Assert.Equal(6.0 / 7, match.Changes[1].Score!.Value, 12);
    }

    // Split and merge (§5).

    [Fact]
    public void ATestSplitInTwoIsTwoSplits()
    {
        TestMatch match = Run(F("a.cs", [T("A", Body(X, Y))], [T("A", X), T("A2", Y)]));

        Assert.Equal(["split a.cs:A -> a.cs:A name -", "split a.cs:A -> a.cs:A2 containment 1.000"], Lines(match));
        Assert.Equal([true, false], match.Changes.Select(c => c.IsPrimary));
        PairingCandidate part = Assert.Single(match.Candidates);
        Assert.Equal((PairingMeasure.Containment, CandidateOutcome.Split), (part.Measure, part.Outcome));
    }

    [Fact]
    public void ASplitWithoutASuccessorNeedsTwoParts()
    {
        Assert.Equal(
            ["split a.cs:A -> a.cs:B containment 1.000", "split a.cs:A -> a.cs:C containment 1.000"],
            Lines(Run(F("a.cs", [T("A", Body(X, Y))], [T("B", X), T("C", Y)]))));

        TestMatch one = Run(F("a.cs", [T("A", Body(X, Y))], [T("B", X)]));
        Assert.Equal(["deleted a.cs:A -> - - -", "added - -> a.cs:B - -"], Lines(one));
        Assert.Contains(one.Candidates, c => c is { Measure: PairingMeasure.Containment, Outcome: CandidateOutcome.Rejected });
    }

    [Fact]
    public void ACopiedTestIsNotASplitPart()
    {
        // B is A copied and extended; A itself lost nothing.
        TestMatch match = Run(F("a.cs", [T("A", X)], [T("A", X), T("B", Body(X, W("b", 1, 3)))]));

        Assert.Equal(["unchanged a.cs:A -> a.cs:A name -", "added - -> a.cs:B - -"], Lines(match));
        Assert.Equal(CandidateOutcome.Rejected, Assert.Single(match.Candidates).Outcome);
    }

    [Fact]
    public void APartNeedsALeadOverOtherOldTests()
    {
        // P is all in A and all in C: it can't be told which it came from.
        TestMatch match = Run(F("a.cs", [T("A", Body(X, Y)), T("C", Body(Y, Unrelated))], [T("A", X), T("P", Y)]));

        Assert.Equal(["modified a.cs:A -> a.cs:A name -", "deleted a.cs:C -> - - -", "added - -> a.cs:P - -"], Lines(match));
        PairingCandidate part = Assert.Single(match.Candidates, c => c.Measure == PairingMeasure.Containment && c.Old.Test.Name == "A" && c.New.Test.Name == "P");
        Assert.Equal((1.0, 1.0, CandidateOutcome.Rejected), (part.Score, part.RunnerUp, part.Outcome));
    }

    [Fact]
    public void TestsFoldedIntoOneAreMerged()
    {
        TestMatch match = Run(F("a.cs", [T("A", X), T("B", Y)], [T("A", Body(X, Y))]));

        Assert.Equal(["merged a.cs:A -> a.cs:A name -", "merged a.cs:B -> a.cs:A containment 1.000"], Lines(match));
        Assert.All(match.Changes, c => Assert.True(c.IsPrimary));
        Assert.Equal(CandidateOutcome.Merged, Assert.Single(match.Candidates).Outcome);
    }

    [Fact]
    public void ADeletedNearCopyIsNotMerged()
    {
        // B is a near-copy of A (18 of 20 shingles); A gains an assertion B doesn't hold.
        TestMatch match = Run(F(
            "a.cs",
            [T("A", X), T("B", Body(W("x", 1, 21), W("b", 1, 2)))],
            [T("A", Body(X, W("e", 1, 8)))]));

        Assert.Equal(["modified a.cs:A -> a.cs:A name -", "deleted a.cs:B -> - - -"], Lines(match));
        Assert.Equal(CandidateOutcome.Rejected, Assert.Single(match.Candidates, c => c.Measure == PairingMeasure.Containment).Outcome);
    }

    [Fact]
    public void OneToOneContainmentIsNotAPair()
    {
        // All of A is in B, but B is twice A: Dice 40/63. One piece is not a merge.
        TestMatch match = Run(F("a.cs", [T("A", X)], [T("B", Body(X, Y))]));

        Assert.Equal(["deleted a.cs:A -> - - -", "added - -> a.cs:B - -"], Lines(match));
    }

    [Fact]
    public void AnAmbiguousTestIsNeverSplitOrMerged()
    {
        // A and B both deleted, A' added: an ambiguous rename, not a merge of A and B.
        TestMatch match = Run(F("a.cs", [T("A", Full40), T("B", Full40)], [T("A2", Full40)]));

        Assert.Equal(["deleted a.cs:A -> - - -", "added - -> a.cs:A2 - -", "deleted a.cs:B -> - - -"], Lines(match));
        Assert.DoesNotContain(match.Candidates, c => c.Measure == PairingMeasure.Containment);
    }

    [Fact]
    public void ADisabledTestIsNeverAPiece()
    {
        TestFacts disabled = T("P", Y) with { Disabled = new DisabledFact { How = DisabledHow.CommentedOut } };
        TestMatch match = Run(F("a.cs", [T("A", Body(X, Y))], [T("A", X), disabled]));

        Assert.Equal(["modified a.cs:A -> a.cs:A name -", "added - -> a.cs:P - -"], Lines(match));
    }

    [Fact]
    public void ATestWithADisabledSuccessorIsNotSplit()
    {
        // A is commented out down to X and P takes Y: a split would hide A's live -> disabled pair.
        TestFacts commentedOut = T("A", X) with { Disabled = new DisabledFact { How = DisabledHow.CommentedOut } };
        TestMatch match = Run(F("a.cs", [T("A", Body(X, Y))], [commentedOut, T("P", Y)]));

        Assert.Equal(["modified a.cs:A -> a.cs:A name -", "added - -> a.cs:P - -"], Lines(match));
        Assert.DoesNotContain(match.Candidates, c => c.Measure == PairingMeasure.Containment);
    }

    [Fact]
    public void ATestWithADisabledPredecessorIsNotMerged()
    {
        // A was commented out and comes back holding B too: a merge would hide A's disabled -> live pair.
        TestFacts commentedOut = T("A", X) with { Disabled = new DisabledFact { How = DisabledHow.CommentedOut } };
        TestMatch match = Run(F("a.cs", [commentedOut, T("B", Y)], [T("A", Body(X, Y))]));

        Assert.Equal(["modified a.cs:A -> a.cs:A name -", "deleted a.cs:B -> - - -"], Lines(match));
        Assert.DoesNotContain(match.Candidates, c => c.Measure == PairingMeasure.Containment);
    }

    // Kinds (§6).

    [Fact]
    public void EveryKindHasItsShape()
    {
        List<TestChange> changes =
        [
            .. Run(F("a.cs", [T("A", X), T("M", Y)], [T("A", X), T("M", Unrelated)])).Changes,
            .. Run(F("a.cs", [T("A", Full40)], [T("B", Full40)]), F("b.cs", [T("K", X)], []), F("c.cs", [], [T("K", Y)])).Changes,
            .. Run(F("a.cs", [T("A", Body(X, Y))], [T("A", X), T("A2", Y)])).Changes,
            .. Run(F("a.cs", [T("A", X), T("B", Y)], [T("A", Body(X, Y))])).Changes,
            .. Run(F("a.cs", [T("A", X)], [T("B", Y)])).Changes,
        ];

        Assert.Equal(Enum.GetValues<TestChangeKind>().Order(), changes.Select(c => c.Kind).Distinct().Order());
        Assert.All(changes, c =>
        {
            Assert.Equal(c.Kind != TestChangeKind.Added, c.Old is not null);
            Assert.Equal(c.Kind != TestChangeKind.Deleted, c.New is not null);
            Assert.Equal(c.Kind is TestChangeKind.Added or TestChangeKind.Deleted, c.PairedBy is null);
        });
    }

    [Fact]
    public void AReformattedTestIsUnchanged()
    {
        TestFacts old = WithAssertion(T("A", X), line: 10, text: "Assert.Equal(1, x);");
        TestFacts moved = WithAssertion(T("A", X), line: 14, text: "Assert.Equal( 1,\n x );") with { Span = At(12) };

        Assert.Equal(["unchanged a.cs:A -> a.cs:A name -"], Lines(Run(F("a.cs", [old], [moved]))));
    }

    [Fact]
    public void AChangedAttributeIsModified()
    {
        TestFacts skipped = T("A", X) with { Skip = new SkipFact { How = SkipHow.Attribute, Span = At(1) } };
        TestFacts timed = T("A", X) with
        {
            Timeouts =
            [
                new TimeoutFact
                {
                    Source = "xunit:Timeout",
                    Value = new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = 500 },
                    Span = At(1),
                    Text = "Timeout = 500",
                },
            ],
        };

        Assert.Equal(["modified a.cs:A -> a.cs:A name -"], Lines(Run(F("a.cs", [T("A", X)], [skipped]))));
        Assert.Equal(["modified a.cs:A -> a.cs:A name -"], Lines(Run(F("a.cs", [T("A", X)], [timed]))));
        Assert.Equal(["modified a.cs:A -> a.cs:A name -"], Lines(Run(F("a.cs", [T("A", X, "f1")], [T("A", X, "f2")]))));
    }

    [Fact]
    public void ATestInARenamedFileIsNotMoved()
    {
        TestMatch match = Run(F("tests/New.cs", [T("A", X), T("B", Full40)], [T("A", X), T("C", Full40)], oldPath: "tests/Old.cs"));

        Assert.Equal(
            ["unchanged tests/Old.cs:A -> tests/New.cs:A name -", "renamed tests/Old.cs:B -> tests/New.cs:C body 1.000"],
            Lines(match));
    }

    [Fact]
    public void ACommentedOutTestIsAPairNotADeletion()
    {
        TestFacts commented = T("A", X) with { Disabled = new DisabledFact { How = DisabledHow.CommentedOut } };

        TestChange change = Assert.Single(Run(F("a.cs", [T("A", X)], [commented])).Changes);

        Assert.Equal(TestChangeKind.Modified, change.Kind);
        Assert.NotNull(change.New!.Test.Disabled);
    }

    [Fact]
    public void SplitAndMergeOverrideTheKindButKeepPairedBy()
    {
        TestChange split = Run(F("a.cs", [T("A", Body(X, Y))], [T("A", X), T("A2", Y)])).Changes[0];
        TestChange merged = Run(F("a.cs", [T("A", X, "f1"), T("B", Y)], [T("Renamed", Body(X, Y), "f1")])).Changes[0];

        Assert.Equal((TestChangeKind.Split, TestPairing.Name), (split.Kind, split.PairedBy));
        Assert.Equal((TestChangeKind.Merged, TestPairing.Fingerprint), (merged.Kind, merged.PairedBy));
    }

    // Guard (§3).

    [Fact]
    public void TestsOfANotAnalyzedFileNeverAppear()
    {
        TestMatch match = Run(FactsFixtures.Read("not-analyzed"));

        Assert.Empty(match.Changes);
        Assert.Empty(match.Diagnostics);
    }

    [Fact]
    public void ANotAnalyzedHeadSideHidesDeletionsInItsLanguageOnly()
    {
        TestMatch match = Run(
            F("a.cs", [T("A", X)], []),
            F("b.cs", [], null, newNotAnalyzed: true),
            F("c.py", [T("P", Y)], [], language: "python"));

        Assert.Equal(["deleted c.py:P -> - - -"], Lines(match));
    }

    [Fact]
    public void ANotAnalyzedBaseSideHidesAdditions()
    {
        TestMatch match = Run(
            F("a.cs", [T("K", X)], [T("K", X), T("B", Y)]),
            F("b.cs", null, [], oldNotAnalyzed: true));

        Assert.Equal(["unchanged a.cs:K -> a.cs:K name -"], Lines(match));
    }

    [Fact]
    public void LanguagesNeverPair()
    {
        TestMatch match = Run(F("a.cs", [T("A", X)], null), F("a.py", null, [T("A", X)], language: "python"));

        Assert.Equal(["deleted a.cs:A -> - - -", "added - -> a.py:A - -"], Lines(match));
    }

    // Cap (§8).

    [Fact]
    public void OverTheCapIsXPD028AndTheLanguageHasNoChanges()
    {
        ChangeSetFacts facts = new()
        {
            Files =
            [
                F("a.cs", [T("A", X), T("B", X)], [T("C", X), T("D", X)]),
                F("a.py", [T("P", Y)], [], language: "python"),
            ],
        };

        TestMatch match = TestChangeMatcher.Match(facts, maxCandidatePairs: 3, TestContext.Current.CancellationToken);

        Assert.Equal(["deleted a.py:P -> - - -"], Lines(match));
        Diagnostic diagnostic = Assert.Single(match.Diagnostics);
        Assert.Equal((DiagnosticCodes.TestPairingLimited, DiagnosticSeverity.Warning), (diagnostic.Code, diagnostic.Severity));
        Assert.Contains("csharp", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("2 old and 2 new", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(match.Candidates, c => c.Old.File.Language == "csharp");
    }

    [Fact]
    public void TheCapIsCountedBeforeBodyPairing()
    {
        // Three name pairs and one pool test a side, all one body: D × 4 new + 3 old × E = 7 pairs,
        // not the 16 of every old × every new.
        ChangeSetFacts facts = new()
        {
            Files = [F("a.cs", [T("A", X), T("B", X), T("C", X), T("D", X)], [T("A", X), T("B", X), T("C", X), T("E", X)])],
        };

        Assert.Empty(TestChangeMatcher.Match(facts, 7, TestContext.Current.CancellationToken).Diagnostics);
        Assert.Single(TestChangeMatcher.Match(facts, 6, TestContext.Current.CancellationToken).Diagnostics);
    }

    // Output (§7).

    [Fact]
    public void TheResultDoesNotDependOnInputOrder()
    {
        ChangeSetFacts facts = new()
        {
            Files =
            [
                F("a.cs", [T("A", Full40), T("C", Near(35, "c")), T("S", X)], [T("B", Near(39, "b")), T("S", X), T("Copy", Body(W("x", 1, 22), W("q", 1, 2)))]),
                F("b.cs", [T("Split", Body(Y, Unrelated))], [T("Split", Y), T("Part", Unrelated)]),
                F("c.cs", [T("M1", W("m", 1, 23)), T("M2", W("n", 1, 23))], [T("M", Body(W("m", 1, 23), W("n", 1, 23)))]),
                F("d.cs", [T("Amb", W("k", 1, 30))], [T("Amb1", W("k", 1, 30)), T("Amb2", W("k", 1, 30))]),
                F("e.cs", [T("F", W("f", 1, 9), "fp")], null),
                F("f.cs", null, [T("G", W("g", 1, 9), "fp")]),
                F("g.py", [T("P", X)], [T("P", Y), T("Q", X)], language: "python"),
            ],
        };

        TestMatch expected = Run(facts);
        Assert.Contains(expected.Changes, c => c.Kind == TestChangeKind.Split);
        Assert.Contains(expected.Changes, c => c.Kind == TestChangeKind.Merged);
        Assert.Contains(expected.Changes, c => c.AmbiguousWith.Count > 0);

        for (ulong seed = 1; seed <= 3; seed++)
        {
            TestMatch shuffled = Run(Shuffle(facts, new SplitMix64(seed)));
            Assert.Equal(expected.Changes.Select(MatchingSamples.Full), shuffled.Changes.Select(MatchingSamples.Full));
            Assert.Equal(expected.Candidates.Select(MatchingSamples.Full), shuffled.Candidates.Select(MatchingSamples.Full));
        }
    }

    [Fact]
    public void EveryBodyPoolTestHasItsBestCandidate()
    {
        TestMatch match = Run(F("a.cs", [T("A", Full40), T("C", Near(35, "c")), T("Lone", X)], [T("B", Near(39, "b")), T("Other", Y)]));

        // Lone and Other share no shingle with a pool test: no candidate.
        Assert.Equal(
            [
                "a.cs:A@1 a.cs:B@1 Dice 0.900 0.800 Paired",
                "a.cs:C@11 a.cs:B@1 Dice 0.800 0.900 Outscored",
            ],
            match.Candidates.Where(c => c.Measure == PairingMeasure.Dice).Select(MatchingSamples.Full));
    }

    [Fact]
    public void PairsByFingerprintOrNameHaveNoCandidate()
    {
        TestMatch match = Run(F("a.cs", [T("A", X, "f1"), T("B", Y)], [T("Renamed", X, "f1"), T("B", Body(Y, W("z", 1, 4)))]));

        Assert.Equal(["renamed a.cs:A -> a.cs:Renamed fingerprint -", "modified a.cs:B -> a.cs:B name -"], Lines(match));
        Assert.Empty(match.Candidates);
    }

    [Fact]
    public void ChangesAreOrderedBySubject()
    {
        TestMatch match = Run(
            F("b.cs", [T("Gone", Unrelated)], null),
            F("a.cs", [T("M2", Y), T("M1", X)], [T("Late", W("l", 1, 9)), T("M1", Body(X, Y))]));

        Assert.Equal(
            [
                "added - -> a.cs:Late - -",
                "merged a.cs:M2 -> a.cs:M1 containment 1.000",
                "merged a.cs:M1 -> a.cs:M1 name -",
                "deleted b.cs:Gone -> - - -",
            ],
            Lines(match));
    }

    // Fixtures (§11.1).

    [Fact]
    public void EveryTestOfTheHollowedFixturePairsByNameAndIsModified()
    {
        TestMatch match = Run(FactsFixtures.Read("problem2-hollowed"));

        Assert.NotEmpty(match.Changes);
        Assert.All(match.Changes, c => Assert.Equal((TestChangeKind.Modified, TestPairing.Name), (c.Kind, c.PairedBy)));
    }

    private static TestFacts WithAssertion(TestFacts test, int line, string text) => test with
    {
        Assertions =
        [
            new AssertionFact
            {
                Matcher = "xunit:Assert.Equal",
                Level = AssertionLevel.Exact,
                Span = At(line),
                Text = text,
            },
        ],
    };

    private static ChangeSetFacts Shuffle(ChangeSetFacts facts, SplitMix64 random) => facts with
    {
        Files =
        [
            .. Shuffled(facts.Files, random).Select(f => f with
            {
                Old = f.Old is null ? null : f.Old with { Tests = Shuffled(f.Old.Tests, random) },
                New = f.New is null ? null : f.New with { Tests = Shuffled(f.New.Tests, random) },
            }),
        ],
    };

    private static List<T> Shuffled<T>(IReadOnlyList<T> items, SplitMix64 random)
    {
        List<T> list = [.. items];
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }
}
